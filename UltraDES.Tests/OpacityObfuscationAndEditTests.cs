using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using UltraDES.Opacity;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class OpacityObfuscationAndEditTests
{
    private static State[] States(int count) => Enumerable.Range(0, count).Select(i => new State($"x{i}", Marking.Marked)).ToArray();
    private static Event Signal(string name) => new(name, Controllability.Controllable);

    private static List<List<AbstractEvent>> EnumeratePlantTraces(DFA plant, int maxLength)
    {
        var adj = plant.Transitions.ToLookup(t => t.Origin);
        var results = new List<List<AbstractEvent>> { new() };
        var queue = new Queue<(AbstractState State, List<AbstractEvent> Trace)>();
        queue.Enqueue((plant.InitialState, new List<AbstractEvent>()));

        while (queue.Count > 0)
        {
            var (state, trace) = queue.Dequeue();
            if (trace.Count >= maxLength) continue;
            foreach (var t in adj[state])
            {
                var next = new List<AbstractEvent>(trace) { t.Trigger };
                results.Add(next);
                queue.Enqueue((t.Destination, next));
            }
        }

        return results;
    }

    #region 1. Shuffle & Deletion Opacity Enforcer (+ Utility)

    [Fact]
    public void ShuffleDeletion_DeletionOnly_EnforcesCSOOnNonOpaquePlant()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked); // secret
        var q2 = new State("q2", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1),
            (q1, b, q2),
            (q0, b, q2)
        }, q0, "DeletionPlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var unobs = new HashSet<AbstractEvent>();

        Assert.False(OpacityAlgorithms.CurrentStepOpacity(plant, unobs, secrets, out _));

        var ok = plant.SynthesizeShuffleDeletionOpacityEnforcer(
            secrets, unobs, out var enforcer,
            new ShuffleDeletionEnforcerOptions { AllowShuffle = false, AllowDeletion = true, MaxBufferSize = 0 });

        Assert.True(ok);
        Assert.NotNull(enforcer);
        Assert.True(enforcer.UsesDeletions);
        Assert.False(enforcer.UsesShuffles);
        Assert.Equal(0, enforcer.MaxBufferUsed);

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(enforcer.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void ShuffleDeletion_PureShuffleWithoutDeletion_EnforcesCSOByReordering()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); // secret
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3");
        var q4 = new State("q4", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1),
            (q1, b, q2),
            (q0, b, q3),
            (q3, a, q4)
        }, q0, "ShufflePlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var unobs = new HashSet<AbstractEvent>();

        Assert.False(OpacityAlgorithms.CurrentStepOpacity(plant, unobs, secrets, out _));

        // Without buffer or deletion, infeasible
        Assert.False(plant.SynthesizeShuffleDeletionOpacityEnforcer(
            secrets, unobs, out _,
            new ShuffleDeletionEnforcerOptions { AllowShuffle = false, AllowDeletion = false, MaxBufferSize = 0 }));

        // With buffer size 1 and no deletion, feasible by shuffling [a, b] -> [b, a]
        var ok = plant.SynthesizeShuffleDeletionOpacityEnforcer(
            secrets, unobs, out var enforcer,
            new ShuffleDeletionEnforcerOptions { AllowShuffle = true, AllowDeletion = false, MaxBufferSize = 1 });

        Assert.True(ok);
        Assert.NotNull(enforcer);
        Assert.False(enforcer.UsesDeletions);
        Assert.True(enforcer.UsesShuffles);
        Assert.True(enforcer.MaxBufferUsed <= 1);

        var output = enforcer.Apply(new AbstractEvent[] { a, b });
        Assert.Equal(new AbstractEvent[] { b, a }, output);
        Assert.Empty(enforcer.Simulate(new[] { a, b }).Last().BufferAfter);

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(enforcer.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void ShuffleDeletion_TwoBranchCannotHoldSecretForever()
    {
        var x = States(3);
        var a = Signal("a");
        var b = Signal("b");
        var plant = new DFA(new Transition[] { (x[0], a, x[1]), (x[0], b, x[2]) }, x[0], "TwoBranch");
        Assert.False(plant.SynthesizeShuffleDeletionOpacityEnforcer(new[] { x[1] }, Array.Empty<AbstractEvent>(),
            out _, new ShuffleDeletionEnforcerOptions { AllowDeletion = false }));
    }

    [Fact]
    public void ShuffleDeletion_MustDeferDeletionUntilBranchIsKnown()
    {
        // d cannot be released immediately. Deleting it immediately would make the
        // useful visit on da unreportable, but db has no safe release for d.
        var x = States(7);
        var d = Signal("d");
        var a = Signal("a");
        var b = Signal("b");
        var plant = new DFA(new Transition[]
        {
            (x[0], d, x[1]), (x[1], a, x[2]), (x[1], b, x[3]),
            (x[0], a, x[4]), (x[4], d, x[5]), (x[0], b, x[6])
        }, x[0], "DeferredDeletion");
        var options = new ShuffleDeletionEnforcerOptions
        {
            DeletableEvents = new[] { d }, MaxBufferSize = 0,
            Utility = new ShuffleDeletionUtilitySpec(new[] { new[] { x[2], x[5] } })
        };
        var secrets = new[] { x[1] };
        Assert.False(plant.SynthesizeShuffleDeletionOpacityEnforcer(secrets, Array.Empty<AbstractEvent>(), out _, options));
        options.MaxBufferSize = 1;
        Assert.True(plant.SynthesizeShuffleDeletionOpacityEnforcer(secrets, Array.Empty<AbstractEvent>(), out var policy, options));
        Assert.True(policy.UsesDeletions);
        Assert.Equal(new[] { a, d }, policy.Apply(new[] { d, a }));
        var steps = policy.Simulate(new[] { d, b });
        Assert.Equal(d, Assert.Single(steps[0].BufferAfter));
        Assert.Equal(d, Assert.Single(steps[1].DeletedEvents));
        Assert.False(steps[1].WasDeleted);
        Assert.Equal(b, Assert.Single(steps[1].EmittedEvents));
        Assert.Empty(steps[1].BufferAfter);
        foreach (var trace in EnumeratePlantTraces(plant, 2)) Assert.True(policy.VerifyOutputTraceOpacity(trace));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ShuffleDeletion_Ifac2023Example2_DrainsAndPreservesUtility(int capacity)
    {
        var x = States(9);
        var a = Signal("a");
        var b = Signal("b");
        var c = Signal("c");
        var plant = new DFA(new Transition[]
        {
            (x[0], a, x[1]), (x[1], b, x[2]), (x[2], c, x[3]), (x[1], c, x[4]),
            (x[4], b, x[5]), (x[0], b, x[6]), (x[6], c, x[7]), (x[7], a, x[8])
        }, x[0], "Figure2");
        Assert.True(plant.SynthesizeShuffleDeletionOpacityEnforcer(new[] { x[3] }, Array.Empty<AbstractEvent>(),
            out var policy, new ShuffleDeletionEnforcerOptions
            {
                MaxBufferSize = capacity, AllowDeletion = false,
                Utility = new ShuffleDeletionUtilitySpec(new[] { new[] { x[4] } })
            }));
        var trace = new[] { a, b, c };
        Assert.Equal(new[] { b, c, a }, policy.Apply(trace));
        Assert.Empty(policy.Simulate(trace).Last().BufferAfter);
        Assert.Equal(new[] { a, c }, policy.Apply(new[] { a, c }));
        Assert.False(policy.VerifyOutputTraceOpacity(trace, new[] { Array.Empty<Event>(), Array.Empty<Event>(), new[] { a, c, b } }));
        foreach (var t in EnumeratePlantTraces(plant, 3)) Assert.True(policy.VerifyOutputTraceOpacity(t));
    }

    [Fact]
    public void ShuffleDeletion_FalseUtilityReportRejectedOnRelease()
    {
        var x = States(5);
        var a = Signal("a");
        var b = Signal("b");
        var plant = new DFA(new Transition[]
        {
            (x[0], a, x[1]), (x[1], b, x[2]), (x[0], b, x[3]), (x[3], a, x[4])
        }, x[0], "ShufflePlant");
        var options = new ShuffleDeletionEnforcerOptions
        {
            MaxBufferSize = 1, AllowDeletion = false, Utility = new ShuffleDeletionUtilitySpec(new[] { new[] { x[4] } })
        };
        Assert.False(plant.SynthesizeShuffleDeletionOpacityEnforcer(new[] { x[1] }, Array.Empty<AbstractEvent>(), out _, options));
        // Allow deletion to obtain a policy with the same utility monitor and check the rejected schedule directly.
        options.AllowDeletion = true;
        Assert.True(plant.SynthesizeShuffleDeletionOpacityEnforcer(new[] { x[1] }, Array.Empty<AbstractEvent>(), out var policy, options));
        var trace = new[] { a, b };
        Assert.False(policy.VerifyOutputTraceOpacity(trace, new[] { Array.Empty<Event>(), new[] { b, a } }));
        Assert.True(policy.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void ShuffleDeletion_WithUtilityConstraint_PreservesUtilityStatesAndCriticalEvents()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); // secret
        var q2 = new State("q2", Marking.Marked); // utility U1
        var q3 = new State("q3");
        var q4 = new State("q4", Marking.Marked); // utility U1
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1),
            (q1, b, q2),
            (q0, b, q3),
            (q3, a, q4)
        }, q0, "UtilityPlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var unobs = new HashSet<AbstractEvent>();
        var utility = new ShuffleDeletionUtilitySpec(
            utilityStateSets: new[] { new AbstractState[] { q2, q4 } },
            criticalEvents: new AbstractEvent[] { b });

        // Deletion alone cannot satisfy utility U1 = {q2, q4} because deleting 'a' on [a, b]
        // leaves intruder at {q3} which is outside U1.
        Assert.False(plant.SynthesizeShuffleDeletionOpacityEnforcer(
            secrets, unobs, out _,
            new ShuffleDeletionEnforcerOptions
            {
                AllowShuffle = false,
                AllowDeletion = true,
                MaxBufferSize = 0,
                Utility = utility
            }));

        // With shuffle buffer = 1, [a, b] is reordered to [b, a], landing intruder in {q4} <= U1!
        var ok = plant.SynthesizeShuffleDeletionOpacityEnforcer(
            secrets, unobs, out var enforcer,
            new ShuffleDeletionEnforcerOptions
            {
                AllowShuffle = true,
                AllowDeletion = true,
                MaxBufferSize = 1,
                Utility = utility
            });

        Assert.True(ok);
        Assert.NotNull(enforcer);

        var steps = enforcer.Simulate(new AbstractEvent[] { a, b });
        Assert.Equal(2, steps.Count);
        Assert.False(steps[1].WasDeleted); // critical event 'b' was never deleted

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(enforcer.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void ShuffleDeletion_SecretInitialState_ReturnsFalse()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var plant = new DFA(new Transition[] { (q0, a, q1) }, q0, "InitSecret");

        Assert.False(plant.SynthesizeShuffleDeletionOpacityEnforcer(
            new AbstractState[] { q0 }, Array.Empty<AbstractEvent>(), out var enforcer));
        Assert.Null(enforcer);
    }

    #endregion

    #region 2. Event Replacement Opacity Enforcer

    [Fact]
    public void EventReplacement_ExplicitMap_EnforcesCSOAndBuildsAllEnforcementAutomaton()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); // secret
        var q2 = new State("q2");
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1), (q1, c, q3),
            (q0, b, q2), (q2, c, q4)
        }, q0, "ReplacementPlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var unobs = new HashSet<AbstractEvent>();

        Assert.False(OpacityAlgorithms.CurrentStepOpacity(plant, unobs, secrets, out _));

        var allowed = new Dictionary<AbstractEvent, IEnumerable<AbstractEvent>>
        {
            [a] = new AbstractEvent[] { a, b },
            [b] = new AbstractEvent[] { b },
            [c] = new AbstractEvent[] { c }
        };

        var ok = plant.SynthesizeEventReplacementOpacityEnforcer(secrets, unobs, allowed, out var enforcer);
        Assert.True(ok);
        Assert.NotNull(enforcer);
        Assert.True(enforcer.AllEnforcementAutomaton.Size > 0);
        Assert.Equal(b, enforcer.GetReplacement(enforcer.EnforcerAutomaton.InitialState, a));

        Assert.Equal(new AbstractEvent[] { b, c }, enforcer.Apply(new AbstractEvent[] { a, c }));
        Assert.Equal(new AbstractEvent[] { b, c }, enforcer.Apply(new AbstractEvent[] { b, c }));

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(enforcer.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void EventReplacement_MultiChannelOverload_DistinguishesFeasibleAndInfeasibleChannels()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); // secret
        var q2 = new State("q2");
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1), (q1, c, q3),
            (q0, b, q2), (q2, c, q4)
        }, q0, "ChannelPlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var unobs = new HashSet<AbstractEvent>();

        // Channel {a, c} cannot replace 'a' with 'b' -> infeasible
        Assert.False(plant.SynthesizeEventReplacementOpacityEnforcer(
            secrets, unobs, new[] { new AbstractEvent[] { a, c } }, out var infeasible));
        Assert.Null(infeasible);

        // Channel {a, b} allows replacing 'a' with 'b' -> feasible
        Assert.True(plant.SynthesizeEventReplacementOpacityEnforcer(
            secrets, unobs, new[] { new AbstractEvent[] { a, b } }, out var feasible));
        Assert.NotNull(feasible);
        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(feasible.VerifyOutputTraceOpacity(trace));
    }

    private static (DFA Plant, State[] Secrets, Event[][] Channels) NavalFleet()
    {
        // Reis, Carvalho and Moreira (IFAC 2024), Fig. 4, with the state numbering from Table 1.
        var x = States(8);
        var b1 = Signal("b1");
        var r1 = Signal("r1");
        var b2 = Signal("b2");
        var r2 = Signal("r2");
        var b3 = Signal("b3");
        var r3 = Signal("r3");
        var fleet = new DFA(new Transition[]
        {
            (x[0], b1, x[1]), (x[0], b2, x[4]), (x[0], b3, x[6]),
            (x[1], r1, x[0]), (x[1], b2, x[5]), (x[1], b3, x[7]),
            (x[2], r1, x[3]), (x[2], r2, x[7]), (x[2], r3, x[5]),
            (x[3], r2, x[6]), (x[3], r3, x[4]), (x[3], b1, x[2]),
            (x[4], r2, x[0]), (x[4], b1, x[5]), (x[4], b3, x[3]),
            (x[5], r1, x[4]), (x[5], r2, x[1]), (x[5], b3, x[2]),
            (x[6], r3, x[0]), (x[6], b1, x[7]), (x[6], b2, x[3]),
            (x[7], r1, x[6]), (x[7], r3, x[1]), (x[7], b2, x[2])
        }, x[0], "Fleet");
        return (fleet, new[] { x[1], x[2], x[5], x[7] }, new[] { new[] { b1, r1 }, new[] { b2, r2 }, new[] { b3, r3 } });
    }

    [Fact]
    public void MultiChannelOper_Ifac2024Example5_ReproducesBothAutomata()
    {
        var (fleet, secrets, channels) = NavalFleet();
        Assert.True(fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(secrets, channels,
            new Dictionary<int, int> { [0] = 1 }, out var oper));
        Assert.Equal(160, oper.CombinedAutomaton.Size);
        Assert.Equal(424, oper.CombinedAutomaton.Transitions.Count());
        Assert.Same(oper.ObfuscationMapAutomaton, oper.AllEnforcementAutomaton);
        Assert.Equal(96, oper.ObfuscationMapAutomaton.Size);
        Assert.Equal(216, oper.ObfuscationMapAutomaton.Transitions.Count());
        Assert.Equal(0, Assert.Single(oper.AttackedChannels));
        Assert.Equal(1, oper.SilenceBounds[0]);
        Assert.Equal(12, oper.CombinedAutomaton.Events.Count());
        Assert.Empty(fleet.Events.Intersect(oper.ReportEvents.Values));

        // A1: r1 is possible from the attacker's all-states start, even before the first breakdown.
        var gm = oper.CombinedAutomaton;
        var pending = gm.Transitions.Single(t => t.Origin == gm.InitialState && t.Trigger == channels[0][0]).Destination;
        Assert.Contains(gm.Transitions, t => t.Origin == pending && t.Trigger == oper.ReportEvents[channels[0][1]]);
    }

    [Fact]
    public void MultiChannelOper_FleetPolicy_SatisfiesAllObjectivesAtEveryPrefix()
    {
        var (fleet, secrets, channels) = NavalFleet();
        Assert.True(fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(secrets, channels,
            new Dictionary<int, int> { [0] = 1 }, out var oper));
        var b1 = channels[0][0];
        var r1 = channels[0][1];
        var b2 = channels[1][0];
        Assert.Equal(b2, oper.GetReplacement(oper.EnforcerAutomaton.InitialState, b1));
        Assert.Equal(new[] { b2, b1, r1 }, oper.Apply(new[] { b1, r1, b1 }));

        var next = fleet.Transitions.ToDictionary(t => (t.Origin, t.Trigger), t => t.Destination);
        foreach (var trace in EnumeratePlantTraces(fleet, 5))
        {
            var steps = oper.Simulate(trace);
            Assert.Equal(trace, steps.Select(s => s.InputEvent));
            Assert.Equal(oper.Apply(trace), steps.Select(s => s.ReportedEvent));
            Assert.True(oper.VerifyOutputTraceOpacity(trace));
            var actual = fleet.InitialState;
            var silent = 0;
            var expectsBreakdown = true;
            foreach (var step in steps)
            {
                actual = next[(actual, step.InputEvent)];
                Assert.Contains(step.InputEvent, channels[step.InputChannel]);
                Assert.Contains(step.ReportedEvent, oper.Channels[step.ReportedChannel]);
                if (step.ReportedChannel == 0)
                {
                    // O2: P_a(L(G)) consists of prefixes of (b1 r1)*, starting with b1.
                    Assert.Equal(expectsBreakdown ? b1 : r1, step.ReportedEvent);
                    expectsBreakdown = !expectsBreakdown;
                }
                // O1: by Fig. 5 exactly the estimate after b1 is secret-only.
                if (secrets.Contains(actual)) Assert.True(expectsBreakdown);
                if (step.InputChannel == 0) silent = step.ReportedChannel == 0 ? 0 : silent + 1;
                Assert.InRange(silent, 0, 1); // O3, even across intervening events from other ships.
            }
        }
    }

    [Fact]
    public void MultiChannelOper_FleetVerifier_RejectsEachViolationIndependently()
    {
        var (fleet, secrets, channels) = NavalFleet();
        Assert.True(fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(secrets, channels,
            new Dictionary<int, int> { [0] = 1 }, out var oper));
        var b1 = channels[0][0];
        var r1 = channels[0][1];
        var b2 = channels[1][0];
        var b3 = channels[2][0];
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { b1 }, new[] { b1 })); // O1
        Assert.True(oper.VerifyOutputTraceOpacity(new[] { b2 }, new[] { b1 })); // actual state public
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { b2, b1 }, new[] { b1, b2 })); // O1 after invisible report
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { b1 }, new[] { r1 })); // O2, despite A1
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { b1, b2, r1 }, new[] { b2, b2, b3 })); // O3
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { b2 }, new[] { b3 })); // Algorithm 1
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { r1 }, new[] { b2 })); // infeasible input
        Assert.False(oper.VerifyOutputTraceOpacity(new[] { b1 }, Array.Empty<Event>()));
        Assert.False(oper.VerifyOutputTraceOpacity(Array.Empty<Event>(), new[] { b1 }));
        Assert.Throws<InvalidOperationException>(() => oper.Apply(new[] { r1 }));
    }

    [Fact]
    public void MultiChannelOper_FleetWithoutSilence_CannotReportFirstBreakdown()
    {
        var (fleet, secrets, channels) = NavalFleet();
        Assert.False(fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(secrets, channels,
            new Dictionary<int, int> { [0] = 0 }, out var oper));
        Assert.Null(oper);
    }

    [Fact]
    public void MultiChannelOper_TwoAttackedChannels_CountOnlyTheirOwnOccurrences()
    {
        var x = States(1)[0];
        var a = Signal("a");
        var b = Signal("b");
        var c = Signal("a_r"); // A plant event must never collide with a report label.
        var plant = new DFA(new Transition[] { (x, a, x), (x, b, x), (x, c, x) }, x, "Counters");
        var bounds = new Dictionary<int, int> { [0] = 1, [1] = 2 };
        var channels = new[] { new[] { a }, new[] { b }, new[] { c } };
        Assert.True(plant.SynthesizeMultiChannelEventReplacementOpacityEnforcer(Array.Empty<State>(), channels, bounds, out var oper));
        Assert.Equal(24, oper.CombinedAutomaton.Size); // 2 x 3 counter vectors, four reporter phases
        Assert.Equal(62, oper.ObfuscationMapAutomaton.Transitions.Count());
        Assert.Empty(plant.Events.Intersect(oper.ReportEvents.Values));
        var trace = new[] { a, b, b, a, b };
        Assert.Equal(trace, oper.Apply(trace));
        Assert.True(oper.VerifyOutputTraceOpacity(trace, new[] { b, a, c, a, b }));
        // Reporting b as a does not reset the pending diversion count of a (Algorithm 2, line 6).
        Assert.False(oper.VerifyOutputTraceOpacity(trace, new[] { b, a, c, c, b }));
        Assert.False(oper.VerifyOutputTraceOpacity(trace, new[] { b, a, c, a, c }));
    }

    [Fact]
    public void MultiChannelOper_AllStatesStart_CanConcealAnInitiallySecretState()
    {
        var x = States(2);
        var a = Signal("a");
        var plant = new DFA(new Transition[] { (x[0], a, x[1]) }, x[0], "SecretStart");
        var channels = new[] { new[] { a } };
        var bounds = new Dictionary<int, int> { [0] = 0 };
        Assert.True(plant.SynthesizeMultiChannelEventReplacementOpacityEnforcer(new[] { x[0] }, channels, bounds, out var oper));
        Assert.True(oper.VerifyOutputTraceOpacity(Array.Empty<Event>()));
        Assert.Equal(a, Assert.Single(oper.Apply(new[] { a })));
        Assert.False(plant.SynthesizeMultiChannelEventReplacementOpacityEnforcer(x, channels, bounds, out _));
    }

    [Fact]
    public void MultiChannelOper_UnavoidableDisclosureAfterTwoInputs_RemovesInitialState()
    {
        var x = States(3);
        var a = Signal("a");
        var plant = new DFA(new Transition[] { (x[0], a, x[1]), (x[1], a, x[2]) }, x[0], "TwoSteps");
        Assert.False(plant.SynthesizeMultiChannelEventReplacementOpacityEnforcer(new[] { x[2] },
            new[] { new[] { a } }, new Dictionary<int, int> { [0] = 0 }, out var oper));
        Assert.Null(oper);
    }

    [Fact]
    public void MultiChannelOper_RequiresPartitionAndValidSilenceBounds()
    {
        var (fleet, secrets, channels) = NavalFleet();
        var bounds = new Dictionary<int, int> { [0] = 1 };
        Assert.Throws<ArgumentException>(() => fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(
            secrets, channels.Take(2), bounds, out _));
        Assert.Throws<ArgumentException>(() => fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(
            secrets, channels.Append(channels[0]), bounds, out _));
        Assert.Throws<ArgumentException>(() => fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(
            secrets, channels.Append(Array.Empty<Event>()), bounds, out _));
        Assert.Throws<ArgumentException>(() => fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(
            secrets, channels, new Dictionary<int, int> { [3] = 1 }, out _));
        Assert.Throws<ArgumentException>(() => fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(
            secrets, channels, new Dictionary<int, int> { [0] = -1 }, out _));
        Assert.Throws<ArgumentNullException>(() => fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(
            secrets, channels, null!, out _));
    }

    #endregion

    #region 3. Edit Functions with Incomparable Observations

    [Fact]
    public void EditFunction_CannotInsertIntruderOnlyEvent()
    {
        var q = States(7);
        var a = Signal("a");
        var b = Signal("b");
        var d = Signal("d");
        var i = Signal("i");
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[6]), (q[0], d, q[1]), (q[1], b, q[2]), (q[2], i, q[5]),
            (q[0], i, q[3]), (q[3], b, q[4]), (q[4], i, q[4])
        }, q[0], "InsertionAlphabet");
        Assert.False(plant.SynthesizeEditFunctionOpacityEnforcer(new[] { q[2], q[5] }, new[] { a, d, b },
            new[] { i, b }, out _, new EditFunctionOptions { AllowDeletion = false }));
    }

    [Fact]
    public void EditFunction_CannotAppendInsertionAfterKeptEvent()
    {
        var q = States(5);
        var a = Signal("a");
        var b = Signal("b");
        var i = Signal("i");
        // Only the forbidden suffix a -> ab would disguise the subsequent intruder-only i.
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[1], i, q[2]), (q[1], b, q[3]), (q[3], i, q[4])
        }, q[0], "NoSuffix");
        Assert.False(plant.SynthesizeEditFunctionOpacityEnforcer(new[] { q[2] }, new[] { a, b }, new[] { a, b, i },
            out _, new EditFunctionOptions { AllowDeletion = false, AllowSubstitution = false }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditFunction_SecretOnlyEstimateAllowedWhenActualStateIsPublic(bool substitutionOnly)
    {
        var q = States(6);
        var a = Signal("a");
        var b = Signal("b");
        var i = Signal("i");
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[1], i, q[3]), (q[0], b, q[2]), (q[2], i, q[5])
        }, q[0], "Confidentiality");
        var options = substitutionOnly ? new EditFunctionOptions { AllowInsertion = false, AllowDeletion = false } : null;
        Assert.True(plant.SynthesizeEditFunctionOpacityEnforcer(new[] { q[2], q[3] }, new[] { a, b },
            new[] { a, b, i }, out var edit, options));
        Assert.Equal(new[] { b, i }, edit.Apply(new[] { a, i }));
        Assert.Equal(new[] { a, i }, edit.Apply(new[] { b, i }));
        foreach (var trace in EnumeratePlantTraces(plant, 2)) Assert.True(edit.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void EditFunction_IncomparableAlphabets_EnforcesCSOByInsertingOnDefenderOnlyEvent()
    {
        // Sigma_d = {a, b, d}, Sigma_i = {a, b, i} -> strictly incomparable!
        // Plant:
        //   q0 -d-> q1 -i-> q2 (secret)  [intruder sees only 'i' -> reveals q2!]
        //   q0 -a-> q3 -i-> q4 (non-secret)
        //   q0 -b-> q5 (non-secret)
        // Defender cannot see or block 'i', so upon seeing defender-only event 'd',
        // the defender proactively inserts 'a'; when 'i' occurs unintercepted, intruder sees [a, i] -> {q4}!
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var q2 = new State("q2", Marking.Marked); // secret
        var q3 = new State("q3");
        var q4 = new State("q4", Marking.Marked);
        var q5 = new State("q5", Marking.Marked);

        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);
        var i = new Event("i", Controllability.Uncontrollable);

        var plant = new DFA(new Transition[]
        {
            (q0, d, q1), (q1, i, q2),
            (q0, a, q3), (q3, i, q4),
            (q0, b, q5)
        }, q0, "IncomparablePlant");

        var secrets = new HashSet<AbstractState> { q2 };
        var defenderObs = new AbstractEvent[] { a, b, d };
        var intruderObs = new AbstractEvent[] { a, b, i };

        // Verify open-loop plant is NOT CSO against the intruder
        var unobsForIntruder = new HashSet<AbstractEvent> { d };
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(plant, unobsForIntruder, secrets, out _));

        // Without insertion, defender cannot cover intruder-only event 'i'
        Assert.False(plant.SynthesizeEditFunctionOpacityEnforcer(
            secrets, defenderObs, intruderObs, out _,
            new EditFunctionOptions { AllowInsertion = false, AllowDeletion = true, AllowSubstitution = true }));

        // With insertion enabled, defender inserts 'a' when observing 'd'
        var ok = plant.SynthesizeEditFunctionOpacityEnforcer(
            secrets, defenderObs, intruderObs, out var editFn,
            new EditFunctionOptions { AllowInsertion = true, AllowDeletion = true, AllowSubstitution = true, MaxInsertionLength = 1 });

        Assert.True(ok);
        Assert.NotNull(editFn);
        Assert.True(editFn.AreObservationsIncomparable);

        var intruderView = editFn.Apply(new AbstractEvent[] { d, i });
        Assert.Equal(new AbstractEvent[] { a, i }, intruderView);

        var steps = editFn.Simulate(new AbstractEvent[] { d, i });
        Assert.Equal(2, steps.Count);
        Assert.True(steps[0].ObservedByDefender);
        Assert.False(steps[1].ObservedByDefender);
        Assert.Equal(new AbstractEvent[] { i }, steps[1].EmittedToIntruder);

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(editFn.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void EditFunction_IncomparableAlphabets_InfeasibleWhenUninterceptableIntruderEventRevealsSecret()
    {
        // q0 -i-> q1 (secret), where i is in Sigma_i  Sigma_d -> defender cannot intervene before i
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked); // secret
        var q2 = new State("q2", Marking.Marked);
        var d = new Event("d", Controllability.Controllable);
        var i = new Event("i", Controllability.Uncontrollable);

        var plant = new DFA(new Transition[]
        {
            (q0, i, q1),
            (q0, d, q2)
        }, q0, "InfeasibleIncomparable");

        var ok = plant.SynthesizeEditFunctionOpacityEnforcer(
            new AbstractState[] { q1 },
            new AbstractEvent[] { d },
            new AbstractEvent[] { i },
            out var editFn);

        Assert.False(ok);
        Assert.Null(editFn);
    }

    [Fact]
    public void EditFunction_SubstitutionAndDeletionWithIncomparableAlphabets_EnforcesCSO()
    {
        // Sigma_d = {a, b, d}, Sigma_i = {a, b, i}
        // q0 -a-> q1 (secret) -i-> q2
        // q0 -b-> q3 -i-> q4
        // q0 -d-> q5
        // Substituting shared event 'a' with 'b' keeps intruder at {q3} then {q4} when 'i' occurs!
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); // secret
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3");
        var q4 = new State("q4", Marking.Marked);
        var q5 = new State("q5", Marking.Marked);

        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);
        var i = new Event("i", Controllability.Uncontrollable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1), (q1, i, q2),
            (q0, b, q3), (q3, i, q4),
            (q0, d, q5)
        }, q0, "SubIncomparable");

        var ok = plant.SynthesizeEditFunctionOpacityEnforcer(
            new AbstractState[] { q1 },
            new AbstractEvent[] { a, b, d },
            new AbstractEvent[] { a, b, i },
            out var editFn,
            new EditFunctionOptions { AllowInsertion = false, AllowDeletion = false, AllowSubstitution = true });

        Assert.True(ok);
        Assert.NotNull(editFn);
        Assert.True(editFn.AreObservationsIncomparable);
        Assert.Equal(new AbstractEvent[] { b, i }, editFn.Apply(new AbstractEvent[] { a, i }));

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(editFn.VerifyOutputTraceOpacity(trace));
    }

    #endregion

    #region 4. Distributed Secret Securing

    [Fact]
    public void DistributedSecretSecuring_TwoAgentsCoordinating_FeasibleAndVerified()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var q2 = new State("q2", Marking.Marked); // secret 1
        var q3 = new State("q3");
        var q4 = new State("q4", Marking.Marked); // secret 2
        var q5 = new State("q5", Marking.Marked);
        var q6 = new State("q6", Marking.Marked);

        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c1 = new Event("c1", Controllability.Controllable);
        var c2 = new Event("c2", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1), (q1, c1, q2), (q1, u, q5),
            (q0, b, q3), (q3, c2, q4), (q3, u, q6)
        }, q0, "TwoAgentPlant");

        var secrets = new HashSet<AbstractState> { q2, q4 };
        var intruderObs = new AbstractEvent[] { a, b, c1, c2, u };

        var agent1 = new DecentralizedControlSite("A1", new AbstractEvent[] { a, c1 }, new AbstractEvent[] { c1 });
        var agent2 = new DecentralizedControlSite("A2", new AbstractEvent[] { b, c2 }, new AbstractEvent[] { c2 });

        // Agent 1 alone cannot prevent secret 2 (c2 is uncontrollable by A1)
        Assert.False(plant.SynthesizeDistributedSecretSecuring(
            secrets, intruderObs, new[] { agent1 }, out var singleRes));
        Assert.False(singleRes.IsFeasible);
        Assert.False(singleRes.IsCentrallyEnforceable);

        // Coordinating A1 and A2 secures both secrets!
        var ok = plant.SynthesizeDistributedSecretSecuring(
            secrets, intruderObs, new[] { agent1, agent2 }, out var res);

        Assert.True(ok);
        Assert.True(res.IsFeasible);
        Assert.False(res.IsAlreadyOpaque);
        Assert.True(res.IsCentrallyEnforceable);
        Assert.Equal(2, res.LocalSupervisors.Count);
        Assert.NotNull(res.ClosedLoopAutomaton);

        Assert.All(res.LocalSupervisors.Values, s => Assert.True(plant.Events.ToHashSet().SetEquals(s.Events)));
        var composed = DFA.ParallelComposition(plant, res.LocalSupervisors["A1"], res.LocalSupervisors["A2"]);
        Assert.Equal(5, composed.Size);
        Assert.Equal(4, composed.Transitions.Count());
        Assert.DoesNotContain(composed.Transitions, t => t.Trigger == c1 || t.Trigger == c2);
        var productSecrets = composed.States.Where(s => secrets.Contains(s.S[0])).ToHashSet();
        Assert.Empty(productSecrets);
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(composed, new(), productSecrets, out _));

        // Verify closed-loop automaton is CSO, controllable, and coobservable for {A1, A2}
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(
            res.ClosedLoopAutomaton, new HashSet<AbstractEvent>(), secrets, out _));
        Assert.True(DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            plant, res.ClosedLoopAutomaton, secrets, intruderObs, new[] { agent1, agent2 }, out var reason));
        Assert.Null(reason);
    }

    [Fact]
    public void DistributedSecretSecuring_BlindAgentBlocksOnlyEventInComposition()
    {
        var start = new State("start");
        var secret = new State("secret");
        var c = new Event("c", Controllability.Controllable);
        var plant = new DFA(new Transition[] { (start, c, secret) }, start, "Blind");
        var agent = new DecentralizedControlSite("A", Array.Empty<AbstractEvent>(), new[] { c });
        Assert.True(plant.SynthesizeDistributedSecretSecuring(new[] { secret }, new[] { c }, new[] { agent }, out var result));
        var supervisor = result.LocalSupervisors["A"];
        Assert.Equal(c, Assert.Single(supervisor.Events));
        Assert.Empty(supervisor.Transitions);
        var composed = DFA.ParallelComposition(plant, supervisor);
        Assert.Equal(start, Assert.Single(composed.States).S[0]);
        Assert.Empty(composed.Transitions);
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(composed, new(), new() { new CompoundState(new[] { secret, supervisor.InitialState }) }, out _));
    }

    [Fact]
    public void DistributedSecretSecuring_RepeatedSecretIsRecognizedUnderStrongerObservation()
    {
        var start = new State("start");
        var secret = new State("secret");
        var bad = new State("bad");
        var h = new Event("h", Controllability.Uncontrollable);
        var a = new Event("a", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var plant = new DFA(new Transition[] { (start, h, secret), (start, a, secret), (start, c, bad) }, start, "Copies");
        var agents = new[] { new DecentralizedControlSite("A", new[] { a, c }, new[] { c }) };
        var secrets = new HashSet<AbstractState> { secret, bad };
        Assert.True(plant.SynthesizeDistributedSecretSecuring(secrets, new[] { c }, agents, out var result));
        var loop = result.ClosedLoopAutomaton;
        Assert.Equal(3, loop.Size);
        Assert.NotEqual(secret, loop.Transitions.Single(t => t.Trigger == a).Destination);
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(loop, new() { a, h }, secrets, out _));
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(loop, new() { h }, secrets, out _));
        Assert.False(DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            plant, loop, secrets, new[] { a, c }, agents, out var reason));
        Assert.Contains("opacity", reason);
    }

    [Fact]
    public void DistributedSecretSecuring_CentrallyEnforceableButDistributedlyInfeasible_ReturnsFalse()
    {
        // Branch 1: q0 -a-> q1 -c-> q2 -d-> q7 (secret)  [intruder sees a d -> must disable c after a]
        // Branch 2: q0 -b-> q3 -e-> q4 (secret, e uncontrollable)
        //           q0 -b-> q3 -c-> q5 -e-> q6 (non-secret)  [intruder sees b e -> {q4, q6} safe ONLY if c enabled after b!]
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var q2 = new State("q2");
        var q3 = new State("q3");
        var q4 = new State("q4", Marking.Marked); // secret
        var q5 = new State("q5");
        var q6 = new State("q6", Marking.Marked);
        var q7 = new State("q7", Marking.Marked); // secret

        var a = new Event("a", Controllability.Uncontrollable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Uncontrollable);
        var e = new Event("e", Controllability.Uncontrollable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1), (q1, c, q2), (q2, d, q7),
            (q0, b, q3), (q3, e, q4), (q3, c, q5), (q5, e, q6)
        }, q0, "DistInfeasiblePlant");

        var secrets = new HashSet<AbstractState> { q4, q7 };
        var intruderObs = new AbstractEvent[] { a, b, d, e }; // c is unobservable to intruder

        // Blind agent controlling c cannot distinguish 'a' from 'b': centrally enforceable, distributedly infeasible!
        var blindAgent = new DecentralizedControlSite("Blind", Array.Empty<AbstractEvent>(), new AbstractEvent[] { c });
        var blindOk = plant.VerifyDistributedSecretSecuring(secrets, intruderObs, new[] { blindAgent }, out var blindRes);

        Assert.False(blindOk);
        Assert.False(blindRes.IsFeasible);
        Assert.True(blindRes.IsCentrallyEnforceable);
        Assert.NotNull(blindRes.FailureReason);

        // Once the agent observes 'a', it can disable 'c' after 'a' while keeping 'c' enabled after 'b' -> feasible!
        var informedAgent = new DecentralizedControlSite("Informed", new AbstractEvent[] { a }, new AbstractEvent[] { c });
        var informedOk = plant.SynthesizeDistributedSecretSecuring(secrets, intruderObs, new[] { informedAgent }, out var informedRes);

        Assert.True(informedOk);
        Assert.True(informedRes.IsFeasible);
        Assert.NotNull(informedRes.ClosedLoopAutomaton);
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(
            informedRes.ClosedLoopAutomaton, new HashSet<AbstractEvent> { c }, secrets, out _));
    }

    [Fact]
    public void DistributedSecretSecuring_AlreadyOpaquePlant_ReturnsPermissiveSupervisors()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked); // secret
        var q2 = new State("q2", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q1),
            (q1, u, q2)
        }, q0, "AlreadyOpaque");

        var agent = new DecentralizedControlSite("A1", new AbstractEvent[] { a }, new AbstractEvent[] { a });
        var ok = plant.SynthesizeDistributedSecretSecuring(
            new AbstractState[] { q1 },
            new AbstractEvent[] { a }, // u unobservable -> after a, estimate is {q1, q2} (not all-secret!)
            new[] { agent },
            out var res);

        Assert.True(ok);
        Assert.True(res.IsFeasible);
        Assert.True(res.IsAlreadyOpaque);
        Assert.True(res.IsCentrallyEnforceable);
        Assert.Single(res.LocalSupervisors);
    }

    #endregion

    #region 5. Cyclic Plants, Unobservable Events & Validation

    [Fact]
    public void ShuffleDeletion_CyclicPlantWithUnobservableEvents_EnforcesCSOOnLongTraces()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); // secret
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3");
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        // Cyclic plant with unobservable event u:
        // q0 -u-> q3 -b-> q0, q0 -a-> q1 (secret) -b-> q2 -a-> q0
        var plant = new DFA(new Transition[]
        {
            (q0, u, q3), (q3, b, q0),
            (q0, a, q1), (q1, b, q2), (q2, a, q0)
        }, q0, "CyclicShufflePlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var unobs = new HashSet<AbstractEvent> { u };

        Assert.False(OpacityAlgorithms.CurrentStepOpacity(plant, unobs, secrets, out _));

        var ok = plant.SynthesizeShuffleDeletionOpacityEnforcer(
            secrets, unobs, out var enforcer,
            new ShuffleDeletionEnforcerOptions { MaxBufferSize = 1, AllowShuffle = true, AllowDeletion = true });

        Assert.True(ok);
        Assert.NotNull(enforcer);

        foreach (var trace in EnumeratePlantTraces(plant, 6))
            Assert.True(enforcer.VerifyOutputTraceOpacity(trace));
    }

    [Fact]
    public void DistributedSecretSecuring_CandidateVerification_DetectsOpacityAndControllabilityViolations()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked); // secret
        var q2 = new State("q2", Marking.Marked);
        var u = new Event("u", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        var plant = new DFA(new Transition[]
        {
            (q0, c, q1),
            (q0, u, q2)
        }, q0, "CandPlant");

        var secrets = new HashSet<AbstractState> { q1 };
        var intruderObs = new AbstractEvent[] { c, u };
        var agent = new DecentralizedControlSite("A1", new AbstractEvent[] { c, u }, new AbstractEvent[] { c });

        // Plant itself violates CSO (c reveals q1)
        Assert.False(DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            plant, plant, secrets, intruderObs, new[] { agent }, out var reason1));
        Assert.Contains("opacity", reason1, StringComparison.OrdinalIgnoreCase);

        // Candidate disabling uncontrollable event u violates controllability
        var badCtrl = new DFA(Array.Empty<Transition>(), q0, "BadCtrl");
        Assert.False(DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            plant, badCtrl, secrets, intruderObs, new[] { agent }, out var reason2));
        Assert.Contains("controllable", reason2, StringComparison.OrdinalIgnoreCase);

        // Valid candidate keeping only u passes all checks
        var goodCand = new DFA(new Transition[] { (q0, u, q2) }, q0, "GoodCand");
        Assert.True(DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            plant, goodCand, secrets, intruderObs, new[] { agent }, out var reason3));
        Assert.Null(reason3);
    }

    [Fact]
    public void PublicApis_NullArguments_ThrowArgumentNullException()
    {
        var q0 = new State("q0", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var plant = new DFA(new Transition[] { (q0, a, q0) }, q0, "P");

        Assert.Throws<ArgumentNullException>(() =>
            OpacityObfuscationAlgorithms.SynthesizeShuffleDeletionOpacityEnforcer(
                null!, Array.Empty<AbstractState>(), Array.Empty<AbstractEvent>(), out _));

        Assert.Throws<ArgumentNullException>(() =>
            OpacityObfuscationAlgorithms.SynthesizeEventReplacementOpacityEnforcer(
                plant, Array.Empty<AbstractState>(), Array.Empty<AbstractEvent>(),
                (IDictionary<AbstractEvent, IEnumerable<AbstractEvent>>)null!, out _));

        Assert.Throws<ArgumentNullException>(() =>
            OpacityEditFunctionAlgorithms.SynthesizeEditFunctionOpacityEnforcer(
                plant, Array.Empty<AbstractState>(), null!, Array.Empty<AbstractEvent>(), out _));

        Assert.Throws<ArgumentNullException>(() =>
            DistributedSecretSecuringAlgorithms.SynthesizeDistributedSecretSecuring(
                plant, Array.Empty<AbstractState>(), Array.Empty<AbstractEvent>(), null!, out _));
    }

    #endregion
}
