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

        foreach (var trace in EnumeratePlantTraces(plant, 5))
            Assert.True(enforcer.VerifyOutputTraceOpacity(trace));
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

    #endregion

    #region 3. Edit Functions with Incomparable Observations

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

        // Verify closed-loop automaton is CSO, controllable, and coobservable for {A1, A2}
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(
            res.ClosedLoopAutomaton, new HashSet<AbstractEvent>(), secrets, out _));
        Assert.True(DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            plant, res.ClosedLoopAutomaton, secrets, intruderObs, new[] { agent1, agent2 }, out var reason));
        Assert.Null(reason);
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
