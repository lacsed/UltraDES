using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class CyberAttackAndResilientControlTests
{
    private static void AssertTraceReachesUnsafeOnPlant(
        DFA plant,
        IReadOnlyList<CyberAttackStep> trace,
        HashSet<AbstractState> unsafeStates)
    {
        var current = plant.InitialState;
        var delta = plant.TransitionFunction;
        foreach (var step in trace)
        {
            if (step.PlantEvent != null)
            {
                var next = delta(current, step.PlantEvent);
                Assert.True(next.IsSome, $"Plant transition ({current}, {step.PlantEvent}) in counterexample must exist.");
                current = next.Value;
            }
            Assert.Equal(step.TargetPlantState, current);
        }
        Assert.Contains(current, unsafeStates);
    }

    private static void AssertSupervisorControllableForPlant(DFA plant, DFA supervisor)
    {
        var closedLoop = plant.ParallelCompositionWith(supervisor);
        var plantDelta = plant.TransitionFunction;
        var clDelta = closedLoop.TransitionFunction;
        var supAlpha = new HashSet<AbstractEvent>(supervisor.Events);

        // Build map of reachable (p, s) pairs directly
        var visited = new HashSet<(AbstractState p, AbstractState s)>();
        var queue = new Queue<(AbstractState p, AbstractState s)>();
        var supDelta = supervisor.TransitionFunction;
        var start = (plant.InitialState, supervisor.InitialState);
        visited.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var (p, s) = queue.Dequeue();
            foreach (var ev in plant.Events)
            {
                var nextP = plantDelta(p, ev);
                if (!nextP.IsSome) continue;

                if (!ev.IsControllable && supAlpha.Contains(ev))
                {
                    var nextS = supDelta(s, ev);
                    Assert.True(nextS.IsSome, $"Supervisor disabled uncontrollable event {ev} at ({p}, {s}).");
                    if (visited.Add((nextP.Value, nextS.Value)))
                        queue.Enqueue((nextP.Value, nextS.Value));
                }
                else if (supAlpha.Contains(ev))
                {
                    var nextS = supDelta(s, ev);
                    if (nextS.IsSome && visited.Add((nextP.Value, nextS.Value)))
                        queue.Enqueue((nextP.Value, nextS.Value));
                }
                else
                {
                    if (visited.Add((nextP.Value, s)))
                        queue.Enqueue((nextP.Value, s));
                }
            }
        }
    }

    [Fact]
    public void GfSafeControllability_ObservableActuatorEnablement_SafeWhenUncontrollableReachAvoidsUnsafe()
    {
        // Carvalho et al. (2018) style safety gate:
        // q0 --a(c)--> q1 --b(c)--> q_unsafe
        // Supervisor disables 'a' at q0. Attacker can forcibly enable 'a' (observable).
        // When 'a' occurs, detector IMMEDIATELY detects the attack at q1 and disables all Sigma_c (including 'b').
        // Since q1 cannot reach q_unsafe via uncontrollable events, the system IS GF-safe controllable.
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(
            new[] { new Transition(q0, a, q1), new Transition(q1, b, qUnsafe) },
            q0,
            "SafeGate");

        // Supervisor has alphabet {a, b} with no transitions from s0 (disables a and b)
        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var sup = new DFA(
            new[] { new Transition(s1, a, s1), new Transition(s1, b, s1) },
            s0,
            "Sup");

        var caps = new CyberAttackCapabilities(vulnerableActuators: new[] { a });
        var unsafeSet = new[] { qUnsafe };

        var resVerifier = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Verifier);
        var resDiagnoser = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Diagnoser);

        Assert.True(resVerifier.IsGfSafeControllable);
        Assert.True(resDiagnoser.IsGfSafeControllable);
        Assert.Empty(resVerifier.CounterexampleTrace);
        Assert.Empty(resDiagnoser.CounterexampleTrace);
        Assert.Null(resVerifier.ReachedUnsafeState);
    }

    [Fact]
    public void GfSafeControllability_ObservableActuatorEnablement_UnsafeWhenUncontrollableSuffixReachesUnsafe()
    {
        // q0 --a(c)--> q1 --u(uc)--> q_unsafe
        // Supervisor disables 'a'. Attacker enables 'a': even though 'a' is immediately detected at q1,
        // disabling all controllable events cannot stop uncontrollable event 'u' from reaching q_unsafe!
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        var plant = new DFA(
            new[] { new Transition(q0, a, q1), new Transition(q1, u, qUnsafe) },
            q0,
            "UnsafeGate");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var sup = new DFA(
            new[] { new Transition(s1, a, s1), new Transition(s1, u, s1) },
            s0,
            "Sup");

        var caps = new CyberAttackCapabilities(vulnerableActuators: new[] { a });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        var resVerifier = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Verifier);
        var resDiagnoser = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Diagnoser);

        Assert.False(resVerifier.IsGfSafeControllable);
        Assert.False(resDiagnoser.IsGfSafeControllable);
        Assert.Equal(qUnsafe, resVerifier.ReachedUnsafeState);
        Assert.Equal(qUnsafe, resDiagnoser.ReachedUnsafeState);
        Assert.Contains(resVerifier.CounterexampleTrace, s => s.Kind == CyberAttackKind.ActuatorEnablement);
        AssertTraceReachesUnsafeOnPlant(plant, resVerifier.CounterexampleTrace, unsafeSet);
        AssertTraceReachesUnsafeOnPlant(plant, resDiagnoser.CounterexampleTrace, unsafeSet);
    }

    [Fact]
    public void GfSafeControllability_SensorErasure_DetectsStealthyViolationAndMatchesBothMethods()
    {
        // Plant: q0 --b(c)--> q_safe, q0 --a(c)--> q1 --b(c)--> q_unsafe
        // Nominal supervisor enables both 'a' and 'b' at s0, and disables 'b' at s1 (after seeing 'a').
        // If attacker erases 'a', plant moves q0 -> q1 while supervisor stays at s0 (where 'b' is enabled!),
        // then 'b' fires stealthily to q_unsafe!
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var qSafe = new State("q_safe", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, b, qSafe),
                new Transition(q0, a, q1),
                new Transition(q1, b, qUnsafe)
            },
            q0,
            "ErasurePlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var s2 = new State("s2", Marking.Marked);
        var sup = new DFA(
            new[]
            {
                new Transition(s0, b, s2),
                new Transition(s0, a, s1)
            },
            s0,
            "NominalSup");

        var caps = new CyberAttackCapabilities(erasableSensors: new[] { a });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        var resV = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Verifier);
        var resD = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Diagnoser);

        Assert.False(resV.IsGfSafeControllable);
        Assert.False(resD.IsGfSafeControllable);
        Assert.Contains(resV.CounterexampleTrace, s => s.Kind == CyberAttackKind.SensorErasure && s.PlantEvent.Equals(a));
        AssertTraceReachesUnsafeOnPlant(plant, resV.CounterexampleTrace, unsafeSet);
        AssertTraceReachesUnsafeOnPlant(plant, resD.CounterexampleTrace, unsafeSet);
    }

    [Fact]
    public void GfSafeControllability_SensorInsertion_DetectsStealthyViolation()
    {
        // Plant: q0 --a(c)--> q1 --b(c)--> q_safe, q0 --b(c)--> q_unsafe
        // Nominal supervisor enables 'a' at s0 (disabling 'b'), and enables 'b' at s1 (after seeing 'a').
        // If attacker inserts fake 'a' at q0, supervisor advances s0 -> s1 (enabling 'b') while plant is still at q0,
        // allowing 'b' to drive plant q0 -> q_unsafe stealthily!
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var qSafe = new State("q_safe", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q1, b, qSafe),
                new Transition(q0, b, qUnsafe)
            },
            q0,
            "InsertionPlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Marked);
        var sup = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, b, s2)
            },
            s0,
            "NominalSup");

        var caps = new CyberAttackCapabilities(insertableSensors: new[] { a });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        var resV = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Verifier);
        var resD = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Diagnoser);

        Assert.False(resV.IsGfSafeControllable);
        Assert.False(resD.IsGfSafeControllable);
        Assert.Contains(resV.CounterexampleTrace, s => s.Kind == CyberAttackKind.SensorInsertion && s.ObservedEvent.Equals(a));
        AssertTraceReachesUnsafeOnPlant(plant, resV.CounterexampleTrace, unsafeSet);
        AssertTraceReachesUnsafeOnPlant(plant, resD.CounterexampleTrace, unsafeSet);
    }

    [Fact]
    public void BuildAttackedSystemModel_AndOnlineAttackDetector_DisableControllableEventsOnDetection()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q1, b, q2),
                new Transition(q1, u, q0)
            },
            q0,
            "DetectorPlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var sUnused = new State("s_unused", Marking.Unmarked);
        var sup = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, u, s0),
                new Transition(sUnused, b, sUnused)
            },
            s0,
            "Sup");

        var caps = new CyberAttackCapabilities(
            vulnerableActuators: new[] { b },
            erasableSensors: new[] { a },
            insertableSensors: new[] { b });

        var model = plant.BuildAttackedSystemModel(sup, new[] { q2 }, caps);
        Assert.NotNull(model.Automaton);
        Assert.NotNull(model.NominalClosedLoop);
        Assert.NotNull(model.NominalObserver);
        Assert.NotEmpty(model.AttackEvents);
        Assert.NotEmpty(model.DetectedStates);

        // Verify that from every detected state in the attacked model, no controllable event is enabled
        var detectedSet = new HashSet<AbstractState>(model.DetectedStates);
        foreach (var t in model.Automaton.Transitions)
        {
            if (detectedSet.Contains(t.Origin))
                Assert.False(t.Trigger.IsControllable);
        }

        // Verify OnlineAttackDetector behavior
        var detector = plant.CreateOnlineAttackDetector(sup);
        Assert.False(detector.AttackDetected);
        Assert.Contains(a, detector.CurrentEnabledEvents);

        // Normal observation 'a'
        Assert.False(detector.Observe(a));
        Assert.False(detector.AttackDetected);

        // Unexpected/disabled observation 'b' triggers detection and disables all controllable events
        Assert.True(detector.Observe(b));
        Assert.True(detector.AttackDetected);
        Assert.DoesNotContain(a, detector.CurrentEnabledEvents);
        Assert.DoesNotContain(b, detector.CurrentEnabledEvents);
        Assert.Contains(u, detector.CurrentEnabledEvents);

        detector.Reset();
        Assert.False(detector.AttackDetected);
        Assert.Contains(a, detector.CurrentEnabledEvents);
    }

    [Fact]
    public void NaSecurity_AndSecuritySupervisorSynthesis_ThwartsMitmSensorErasureAndInsertion()
    {
        // Same erasure-vulnerable plant:
        // q0 --b(c)--> q_safe, q0 --a(c)--> q1 --b(c)--> q_unsafe
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var qSafe = new State("q_safe", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, b, qSafe),
                new Transition(q0, a, q1),
                new Transition(q1, b, qUnsafe)
            },
            q0,
            "MitmErasurePlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var s2 = new State("s2", Marking.Marked);
        var nominalSup = new DFA(
            new[]
            {
                new Transition(s0, b, s2),
                new Transition(s0, a, s1)
            },
            s0,
            "NominalSup");

        var mitmCaps = new MitmAttackCapabilities(vulnerableSensorErasure: new[] { a });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        // Nominal supervisor is NOT NA-secure
        var naBefore = plant.IsNaSecure(nominalSup, unsafeSet, mitmCaps);
        Assert.False(naBefore.IsNaSecure);
        Assert.Equal(qUnsafe, naBefore.ReachedUnsafeState);
        AssertTraceReachesUnsafeOnPlant(plant, naBefore.CounterexampleTrace, unsafeSet);

        // Synthesize Security Supervisor
        var synth = plant.SynthesizeSecuritySupervisor(unsafeSet, mitmCaps, nominalSup);
        Assert.True(synth.Success);
        Assert.NotNull(synth.SecuritySupervisor);
        Assert.True(synth.WinningBeliefStates > 0);

        // Synthesized Security Supervisor MUST be NA-secure and controllable
        var naAfter = plant.IsNaSecure(synth.SecuritySupervisor, unsafeSet, mitmCaps);
        Assert.True(naAfter.IsNaSecure);
        Assert.Empty(naAfter.CounterexampleTrace);
        AssertSupervisorControllableForPlant(plant, synth.SecuritySupervisor);
    }

    [Fact]
    public void SecuritySupervisorSynthesis_ReturnsFailureWhenUncontrollableOrCompromisedActuatorForcesUnsafe()
    {
        // q0 --a(c, compromised actuator)--> q_unsafe
        // No security supervisor can prevent a compromised actuator from firing 'a' directly into q_unsafe!
        var q0 = new State("q0", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);

        var plant = new DFA(new[] { new Transition(q0, a, qUnsafe) }, q0, "UnstoppablePlant");
        var mitmCaps = new MitmAttackCapabilities(vulnerableActuatorEnablement: new[] { a });

        var synth = plant.SynthesizeSecuritySupervisor(new[] { qUnsafe }, mitmCaps);
        Assert.False(synth.Success);
        Assert.Null(synth.SecuritySupervisor);
    }

    [Fact]
    public void StealthyAttackSynthesis_SensorReplacement_FindsAttackAndResilientSupervisorEliminatesIt()
    {
        // Plant:
        // q0 --a(c)--> q1 --c(c)--> q_safe
        // q0 --b(c)--> q2 --c(c)--> q_unsafe
        // Nominal supervisor enables 'a', 'b' at s0; after 'a' enables 'c'; after 'b' disables 'c'.
        // Attacker can replace sensor 'b' with 'a': plant moves q0 --b--> q2 while S sees 'a' and enables 'c',
        // driving plant q2 --c--> q_unsafe stealthily!
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var qSafe = new State("q_safe", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q1, c, qSafe),
                new Transition(q0, b, q2),
                new Transition(q2, c, qUnsafe)
            },
            q0,
            "ReplacementPlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Marked);
        var s3 = new State("s3", Marking.Marked);
        var nominalSup = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, c, s3),
                new Transition(s0, b, s2)
            },
            s0,
            "NominalSup");

        var caps = new StealthyAttackCapabilities(
            compromisedSensorReplacements: new Dictionary<AbstractEvent, IEnumerable<AbstractEvent>>
            {
                [b] = new AbstractEvent[] { a }
            });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        // 1. Stealthy attack synthesis finds the sensor-replacement attack on the nominal supervisor
        var attack = plant.SynthesizeStealthyAttack(nominalSup, unsafeSet, caps, StealthyAttackMode.Possibilistic);
        Assert.True(attack.AttackExists);
        Assert.NotNull(attack.AttackerAutomaton);
        Assert.Equal(qUnsafe, attack.ReachedUnsafeState);
        Assert.Contains(attack.WitnessTrace, s => s.Kind == CyberAttackKind.SensorReplacement && s.PlantEvent.Equals(b) && s.ObservedEvent.Equals(a));
        Assert.All(attack.WitnessTrace, s => Assert.False(s.AttackDetected));
        AssertTraceReachesUnsafeOnPlant(plant, attack.WitnessTrace, unsafeSet);

        // 2. Attack-resilient supervisor synthesis eliminates ALL stealthy attacks
        var resSup = plant.SynthesizeAttackResilientSupervisor(unsafeSet, caps, nominalSup);
        Assert.True(resSup.Success);
        Assert.NotNull(resSup.ResilientSupervisor);
        AssertSupervisorControllableForPlant(plant, resSup.ResilientSupervisor);

        // 3. Re-running SynthesizeStealthyAttack against the resilient supervisor finds NO attack!
        var attackAfterPoss = plant.SynthesizeStealthyAttack(resSup.ResilientSupervisor, unsafeSet, caps, StealthyAttackMode.Possibilistic);
        var attackAfterGuar = plant.SynthesizeStealthyAttack(resSup.ResilientSupervisor, unsafeSet, caps, StealthyAttackMode.Guaranteed);
        Assert.False(attackAfterPoss.AttackExists);
        Assert.False(attackAfterGuar.AttackExists);
        Assert.Null(attackAfterPoss.AttackerAutomaton);
        Assert.Empty(attackAfterPoss.WitnessTrace);
    }

    [Fact]
    public void StealthyAttackSynthesis_GuaranteedMode_DistinguishesActuatorDisablementPower()
    {
        // Plant:
        // q0 --safe_ev(c)--> q_safe (deadlock safe)
        // q0 --bad_ev(c, unobs)--> q_unsafe
        // Nominal supervisor enables safe_ev and disables bad_ev.
        // Attacker compromises both safe_ev and bad_ev actuators:
        // - Without actuator disablement: attacker can enable bad_ev (Possibilistic == true),
        //   but cannot stop plant from choosing safe_ev (Guaranteed == false).
        // - With actuator disablement: attacker disables safe_ev and enables bad_ev,
        //   forcing plant into q_unsafe (Guaranteed == true)!
        var q0 = new State("q0", Marking.Marked);
        var qSafe = new State("q_safe", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var safeEv = new Event("safe_ev", Controllability.Controllable);
        var badEv = new Event("bad_ev", Controllability.Controllable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, safeEv, qSafe),
                new Transition(q0, badEv, qUnsafe)
            },
            q0,
            "ChoicePlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var sUnused = new State("s_unused", Marking.Unmarked);
        var sup = new DFA(
            new[]
            {
                new Transition(s0, safeEv, s1),
                new Transition(sUnused, badEv, sUnused)
            },
            s0,
            "ChoiceSup");

        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        var capsNoDisable = new StealthyAttackCapabilities(
            unobservableEvents: new[] { badEv },
            compromisedActuators: new[] { safeEv, badEv },
            canDisableCompromisedActuators: false);

        var possNoDisable = plant.SynthesizeStealthyAttack(sup, unsafeSet, capsNoDisable, StealthyAttackMode.Possibilistic);
        var guarNoDisable = plant.SynthesizeStealthyAttack(sup, unsafeSet, capsNoDisable, StealthyAttackMode.Guaranteed);
        Assert.True(possNoDisable.AttackExists);
        Assert.False(guarNoDisable.AttackExists);

        var capsWithDisable = new StealthyAttackCapabilities(
            unobservableEvents: new[] { badEv },
            compromisedActuators: new[] { safeEv, badEv },
            canDisableCompromisedActuators: true);

        var guarWithDisable = plant.SynthesizeStealthyAttack(sup, unsafeSet, capsWithDisable, StealthyAttackMode.Guaranteed);
        Assert.True(guarWithDisable.AttackExists);
        Assert.Equal(qUnsafe, guarWithDisable.ReachedUnsafeState);
        AssertTraceReachesUnsafeOnPlant(plant, guarWithDisable.WitnessTrace, unsafeSet);
    }

    [Fact]
    public void AttackResilientSupervisor_HandlesCombinedSensorInsertionAndUncontrollableEvents()
    {
        // Plant:
        // q0 --a(c)--> q1 --b(c)--> q_safe
        // q0 --b(c)--> q2 --u(uc)--> q_unsafe
        // q0 --safe(c)--> q_safe
        // Attacker can insert 'a' on the sensor channel.
        // Resilient supervisor must avoid enabling 'b' after an insertable 'a' (or disable 'a' / 'b')
        // while keeping 'safe' enabled and guaranteeing zero stealthy attacks exist.
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var qSafe = new State("q_safe", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var safeEv = new Event("safe", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q1, b, qSafe),
                new Transition(q0, b, q2),
                new Transition(q2, u, qUnsafe),
                new Transition(q0, safeEv, qSafe)
            },
            q0,
            "CombinedPlant");

        var caps = new StealthyAttackCapabilities(compromisedSensorInsertions: new[] { a });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        var res = plant.SynthesizeAttackResilientSupervisor(unsafeSet, caps);
        Assert.True(res.Success);
        Assert.NotNull(res.ResilientSupervisor);
        AssertSupervisorControllableForPlant(plant, res.ResilientSupervisor);

        // Must still allow safeEv from initial state (maximally permissive)
        Assert.True(res.ResilientSupervisor.TransitionFunction(res.ResilientSupervisor.InitialState, safeEv).IsSome);

        // Zero stealthy attacks exist against the resilient supervisor
        var attack = plant.SynthesizeStealthyAttack(res.ResilientSupervisor, unsafeSet, caps);
        Assert.False(attack.AttackExists);
    }

    [Fact]
    public void GfSafeControllability_UnobservableActuatorEnablement_DetectsStealthyViolation()
    {
        // Unobservable controllable event 'e_uo' is disabled by S, but attacker can forcibly enable it stealthily
        // to drive q0 --e_uo--> q_unsafe without producing any observation.
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var qUnsafe = new State("q_unsafe", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var eUo = new Event("e_uo", Controllability.Controllable);

        var plant = new DFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q0, eUo, qUnsafe)
            },
            q0,
            "UnobsActuatorPlant");

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var sUnused = new State("s_unused", Marking.Unmarked);
        var sup = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(sUnused, eUo, sUnused)
            },
            s0,
            "Sup");

        var caps = new CyberAttackCapabilities(
            unobservableEvents: new[] { eUo },
            vulnerableActuators: new[] { eUo });
        var unsafeSet = new HashSet<AbstractState> { qUnsafe };

        var resV = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Verifier);
        var resD = plant.IsGfSafeControllable(sup, unsafeSet, caps, GfSafeVerificationMethod.Diagnoser);

        Assert.False(resV.IsGfSafeControllable);
        Assert.False(resD.IsGfSafeControllable);
        Assert.Contains(resV.CounterexampleTrace, s => s.Kind == CyberAttackKind.ActuatorEnablement && s.ObservedEvent == null);
        AssertTraceReachesUnsafeOnPlant(plant, resV.CounterexampleTrace, unsafeSet);
        AssertTraceReachesUnsafeOnPlant(plant, resD.CounterexampleTrace, unsafeSet);
    }

    [Fact]
    public void GfSafeControllability_EmptyUnsafeSet_IsAlwaysSafe()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var plant = new DFA(new[] { new Transition(q0, a, q1) }, q0, "G");
        var sup = new DFA(new[] { new Transition(q0, a, q1) }, q0, "S");
        var caps = new CyberAttackCapabilities(
            vulnerableActuators: new[] { a },
            erasableSensors: new[] { a },
            insertableSensors: new[] { a });

        Assert.True(plant.IsGfSafeControllable(sup, Array.Empty<AbstractState>(), caps, GfSafeVerificationMethod.Verifier).IsGfSafeControllable);
        Assert.True(plant.IsGfSafeControllable(sup, Array.Empty<AbstractState>(), caps, GfSafeVerificationMethod.Diagnoser).IsGfSafeControllable);
        Assert.True(plant.IsNaSecure(sup, Array.Empty<AbstractState>(), new MitmAttackCapabilities(vulnerableSensorErasure: new[] { a })).IsNaSecure);
        Assert.False(plant.SynthesizeStealthyAttack(sup, Array.Empty<AbstractState>(), new StealthyAttackCapabilities(compromisedSensorDeletions: new[] { a })).AttackExists);
    }

    [Fact]
    public void ArgumentValidation_ThrowsOnNullOrInvalidInputs()
    {
        var q0 = new State("q0", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var dfa = new DFA(new[] { new Transition(q0, a, q0) }, q0, "G");
        var caps = new CyberAttackCapabilities();
        var mitmCaps = new MitmAttackCapabilities();
        var stealthCaps = new StealthyAttackCapabilities();

        Assert.Throws<ArgumentNullException>(() => ((DFA)null!).IsGfSafeControllable(dfa, Array.Empty<AbstractState>(), caps));
        Assert.Throws<ArgumentNullException>(() => dfa.IsGfSafeControllable(null!, Array.Empty<AbstractState>(), caps));
        Assert.Throws<ArgumentNullException>(() => dfa.IsNaSecure(null!, Array.Empty<AbstractState>(), mitmCaps));
        Assert.Throws<ArgumentOutOfRangeException>(() => dfa.SynthesizeSecuritySupervisor(Array.Empty<AbstractState>(), mitmCaps, maxBeliefStates: 0));
        Assert.Throws<ArgumentNullException>(() => dfa.SynthesizeStealthyAttack(null!, Array.Empty<AbstractState>(), stealthCaps));
        Assert.Throws<ArgumentOutOfRangeException>(() => dfa.SynthesizeAttackResilientSupervisor(Array.Empty<AbstractState>(), stealthCaps, maxBeliefStates: -1));
        Assert.Throws<ArgumentException>(() => new CyberAttackCapabilities(vulnerableActuators: new AbstractEvent[] { Epsilon.EpsilonEvent }));
    }
}
