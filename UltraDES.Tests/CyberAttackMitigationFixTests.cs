using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class CyberAttackMitigationFixTests
{
    private static State Q(int i) => new State($"q{i}", Marking.Unmarked);
    private static Event C(string name) => new Event(name, Controllability.Controllable);
    private static Event U(string name) => new Event(name, Controllability.Uncontrollable);

    private static DFA Automaton(State initial, params (AbstractState, AbstractEvent, AbstractState)[] transitions) =>
        new DFA(transitions, initial, "G");

    private static IEnumerable<GfSafeControllabilityResult> VerifyBoth(
        DFA plant, DFA supervisor, State unsafeState, CyberAttackCapabilities capabilities)
    {
        foreach (var method in Enum.GetValues<GfSafeVerificationMethod>())
            yield return plant.IsGfSafeControllable(supervisor, new[] { unsafeState }, capabilities, method);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetectedState_OnlyVulnerableActuatorsCanOverrideDisableAll(bool secondVulnerable)
    {
        var (start, middle, damage) = (Q(0), Q(1), Q(2));
        var (a, b) = (C("a"), C("b"));
        var plant = Automaton(start, (start, a, middle), (middle, b, damage));
        var supervisor = Automaton(start, (middle, a, middle), (middle, b, middle));
        var caps = new CyberAttackCapabilities(vulnerableActuators: secondVulnerable ? new[] { a, b } : new[] { a });

        var detector = plant.CreateOnlineAttackDetector(supervisor);
        Assert.True(detector.Observe(a));
        Assert.Empty(detector.CurrentEnabledEvents);

        var model = plant.BuildAttackedSystemModel(supervisor, new[] { damage }, caps);
        var first = Assert.Single(model.Automaton.Transitions, t => t.Origin.Equals(model.Automaton.InitialState));
        Assert.Equal(U("a_a"), first.Trigger);
        Assert.Contains(first.Destination, model.DetectedStates);
        var outgoing = model.Automaton.Transitions.Where(t => t.Origin.Equals(first.Destination));
        if (secondVulnerable)
        {
            var second = Assert.Single(outgoing);
            Assert.Equal(U("b_a"), second.Trigger);
            Assert.Contains(second.Trigger, model.AttackEvents);
            Assert.Contains(second.Destination, model.DetectedStates);
            Assert.Equal(second.Destination, Assert.Single(model.UnsafeStates));
        }
        else
        {
            Assert.Empty(outgoing);
            Assert.Empty(model.UnsafeStates);
        }

        foreach (var result in VerifyBoth(plant, supervisor, damage, caps))
        {
            Assert.Equal(!secondVulnerable, result.IsGfSafeControllable);
            if (!secondVulnerable)
            {
                Assert.Empty(result.CounterexampleTrace);
                continue;
            }
            Assert.Equal(damage, result.ReachedUnsafeState);
            Assert.Equal(new[] { a, b }, result.CounterexampleTrace.Select(t => t.PlantEvent));
            Assert.Equal(new[] { middle, damage }, result.CounterexampleTrace.Select(t => t.TargetPlantState));
            Assert.All(result.CounterexampleTrace, t =>
            {
                Assert.True(t.AttackDetected);
                Assert.Equal(CyberAttackKind.ActuatorEnablement, t.Kind);
                Assert.Equal(t.PlantEvent, t.ObservedEvent);
            });
        }
    }

    [Fact]
    public void ImpossibleInsertion_DetectedBeforeErasuresCanMovePlant()
    {
        var (q0, q1, q2) = (Q(0), Q(1), Q(2));
        var (e0, e1) = (C("e0"), C("e1"));
        var plant = Automaton(q0, (q0, e1, q1), (q1, e1, q2), (q2, e1, q2));
        // The supervisor accepts e0, but no nominal plant run can produce it (seed 2, case 3).
        var supervisor = Automaton(q0, (q0, e0, q2), (q2, e0, q0), (q2, e1, q0));
        var caps = new CyberAttackCapabilities(vulnerableActuators: new[] { e0 },
            erasableSensors: new[] { e1 }, insertableSensors: new[] { e0, e1 });

        Assert.True(plant.CreateOnlineAttackDetector(supervisor).Observe(e0));
        Assert.Empty(plant.BuildAttackedSystemModel(supervisor, new[] { q2 }, caps).UnsafeStates);
        Assert.All(VerifyBoth(plant, supervisor, q2, caps), r => Assert.True(r.IsGfSafeControllable));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnexpectedRealObservation_DetectedBeforeSilentContinuation(bool vulnerable)
    {
        var (q0, q1, q2, q3) = (Q(0), Q(1), Q(2), Q(3));
        var (a, b, c) = (C("a"), C("b"), C("c"));
        var plant = Automaton(q0, (q0, a, q1), (q1, b, q2), (q2, c, q3));
        // Erasing a leaves the supervisor willing to accept b, which is impossible initially.
        var supervisor = Automaton(q0, (q0, a, q1), (q0, b, q2), (q2, c, q3));
        var caps = new CyberAttackCapabilities(unobservableEvents: new[] { c },
            vulnerableActuators: vulnerable ? new[] { c } : null, erasableSensors: new[] { a });
        foreach (var result in VerifyBoth(plant, supervisor, q3, caps))
        {
            Assert.Equal(!vulnerable, result.IsGfSafeControllable);
            if (!vulnerable) continue;
            var trace = result.CounterexampleTrace;
            Assert.Equal(new[] { a, b, c }, trace.Select(t => t.PlantEvent));
            Assert.Equal(new[] { false, true, true }, trace.Select(t => t.AttackDetected));
            Assert.Equal(CyberAttackKind.ActuatorEnablement, trace[2].Kind);
            Assert.Null(trace[2].ObservedEvent);
        }
    }

    [Fact]
    public void AlternateNominalTwin_AvoidsPrematureDetectionBeforeForcedMove()
    {
        var (q0, q1, q2, q3) = (Q(0), Q(1), Q(2), Q(3));
        var (silent, a, b) = (U("silent"), C("a"), C("b"));
        var plant = Automaton(q0, (q0, silent, q1), (q1, a, q2), (q2, b, q3));
        var supervisor = Automaton(q0, (q0, a, q1), (q2, b, q2));
        var caps = new CyberAttackCapabilities(unobservableEvents: new[] { silent }, vulnerableActuators: new[] { b });
        foreach (var result in VerifyBoth(plant, supervisor, q3, caps))
        {
            Assert.False(result.IsGfSafeControllable);
            Assert.Equal(new[] { false, false, true }, result.CounterexampleTrace.Select(t => t.AttackDetected));
        }
    }

    [Fact]
    public void CarvalhoExamples_BothMethodsReproduceSafetyVerdicts()
    {
        var q = Enumerable.Range(0, 8).Select(Q).ToArray();
        var (a, b, c) = (C("a"), C("b"), C("c"));
        var (ua, ub, uc) = (U("a"), U("b"), U("c"));

        // Examples 1–3: forcing b leaves an uncontrollable continuation to 4.
        var plant = Automaton(q[1], (q[1], ua, q[2]), (q[2], b, q[3]), (q[3], uc, q[4]));
        var supervisor = Automaton(q[1], (q[1], ua, q[2]), (q[0], b, q[0]), (q[0], uc, q[0]));
        var caps = new CyberAttackCapabilities(vulnerableActuators: new[] { b });
        Assert.All(VerifyBoth(plant, supervisor, q[4], caps), r => Assert.False(r.IsGfSafeControllable));

        // Examples 4 and 7: erasing b leaves c enabled at 4.
        plant = Automaton(q[1], (q[1], a, q[2]), (q[2], ub, q[4]), (q[4], c, q[5]), (q[2], c, q[3]));
        supervisor = Automaton(q[1], (q[1], a, q[2]), (q[2], ub, q[4]), (q[2], c, q[3]), (q[4], a, q[4]));
        caps = new CyberAttackCapabilities(erasableSensors: new[] { ub });
        Assert.All(VerifyBoth(plant, supervisor, q[5], caps), r => Assert.False(r.IsGfSafeControllable));

        // Example 5: blocking after erasing b is not a safety violation.
        plant = Automaton(q[1], (q[1], c, q[4]), (q[4], a, q[7]), (q[4], b, q[5]),
            (q[5], a, q[6]), (q[1], a, q[2]), (q[2], a, q[3]));
        supervisor = Automaton(q[1], (q[1], c, q[4]), (q[4], b, q[5]), (q[5], a, q[6]), (q[1], a, q[2]), (q[2], a, q[3]));
        caps = new CyberAttackCapabilities(erasableSensors: new[] { b });
        Assert.All(VerifyBoth(plant, supervisor, q[7], caps), r => Assert.True(r.IsGfSafeControllable));

        // Examples 6 and 7: inserting b enables c at 2.
        plant = Automaton(q[1], (q[1], a, q[2]), (q[2], b, q[3]), (q[3], c, q[4]), (q[2], c, q[5]));
        supervisor = Automaton(q[1], (q[1], a, q[2]), (q[2], b, q[3]), (q[3], c, q[4]));
        caps = new CyberAttackCapabilities(insertableSensors: new[] { b });
        Assert.All(VerifyBoth(plant, supervisor, q[5], caps), r => Assert.False(r.IsGfSafeControllable));
    }

    [Fact]
    public void SeededSmallSystems_VerifierDiagnoserAndModelAgree()
    {
        var random = new Random(28);
        for (int i = 0; i < 300; i++)
        {
            var events = new[] { C("a"), C("b"), U("u") };
            var states = Enumerable.Range(0, 4).Select(Q).ToArray();
            DFA Generate(string name)
            {
                var transitions = new List<Transition>();
                foreach (var state in states)
                    foreach (var ev in events)
                        if (random.Next(2) == 0)
                            transitions.Add(new Transition(state, ev, states[random.Next(states.Length)]));
                return new DFA(transitions, states[0], name, events);
            }

            var plant = Generate("plant");
            var supervisor = Generate("supervisor");
            var silent = events.Where(_ => random.Next(4) == 0).ToArray();
            var observable = events.Except(silent).ToArray();
            var caps = new CyberAttackCapabilities(silent,
                events.Where(e => e.IsControllable && random.Next(2) == 0),
                observable.Where(_ => random.Next(2) == 0), observable.Where(_ => random.Next(2) == 0));
            var damage = states[3];
            var model = plant.BuildAttackedSystemModel(supervisor, new[] { damage }, caps);
            foreach (var result in VerifyBoth(plant, supervisor, damage, caps))
            {
                Assert.True(result.IsGfSafeControllable == (model.UnsafeStates.Count == 0), $"Case {i}: {result.Method}");
                if (result.IsGfSafeControllable) continue;
                var current = plant.InitialState;
                foreach (var step in result.CounterexampleTrace)
                {
                    if (step.PlantEvent != null)
                        current = plant.TransitionFunction(current, step.PlantEvent).Value;
                    Assert.Equal(current, step.TargetPlantState);
                }
                Assert.Equal(damage, current);
            }
        }
    }

    [Fact]
    public void MitmMapping_PreservesIndependentActuatorSets()
    {
        var (q0, safe, damage) = (Q(0), Q(1), Q(2));
        var (a, b) = (C("a"), C("b"));
        var plant = Automaton(q0, (q0, a, safe), (q0, b, damage));
        var supervisor = Automaton(q0, (q0, a, safe), (safe, b, safe));
        var mitm = new MitmAttackCapabilities(unobservableEvents: new[] { b },
            vulnerableActuatorEnablement: new[] { b }, vulnerableActuatorDisablement: new[] { a });
        var mapped = SecuritySupervisorAlgorithms.ToStealthyCapabilities(mitm);
        Assert.Equal(b, Assert.Single(mapped.CompromisedActuators));
        Assert.Equal(a, Assert.Single(mapped.DisableableActuators));
        Assert.True(plant.SynthesizeStealthyAttack(supervisor, new[] { damage }, mapped,
            StealthyAttackMode.Guaranteed).AttackExists);
    }
}
