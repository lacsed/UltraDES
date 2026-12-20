using Xunit;
using static UltraDES.ReplicableHierarchicalControlAlgorithms;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Checks structural replication, interface refinement and coordinated manufacturing cells.</summary>
/// <remarks>The small cases use independent flat synthesis as a generated- and marked-language oracle.
/// The larger cases exercise only the hierarchical path.</remarks>
[Trait("Area", "ReplicableHierarchicalControl")]
public class ReplicableHierarchicalControlTests
{
    private static readonly Event Start = new("start", Controllability.Controllable);
    private static readonly Event Advance = new("advance", Controllability.Uncontrollable);
    private static readonly Event Finish = new("finish", Controllability.Uncontrollable);
    private static readonly Event Override = new("override", Controllability.Controllable);
    private static readonly Event Sync = new("synchronize", Controllability.Controllable);

    private static ReplicableModuleTemplate Workstation(int steps = 2)
    {
        var idle = new State("idle", Marking.Marked);
        var processing = Enumerable.Range(0, steps + 1).Select(i => new State($"process{i}")).ToArray();
        var transitions = new List<Transition>
        {
            (idle, Start, processing[0]), (processing[steps], Finish, idle), (idle, Sync, idle),
            (processing[0], Override, processing[steps])
        };
        for (var i = 0; i < steps; i++) transitions.Add((processing[i], Advance, processing[i + 1]));
        var plant = new DFA(transitions, idle, "machine");

        // An operator may request an override only while idle. Its only plant transition is during
        // processing, so the supervisor must retain the symbol but disable it everywhere.
        var open = new State("open", Marking.Marked);
        var locked = new State("locked");
        var interlock = new DFA(new Transition[]
        {
            (open, Start, locked), (locked, Finish, open), (open, Override, open)
        }, open, "interlock");
        return new ReplicableModuleTemplate("cell", plant, interlock, new[] { Start, Finish, Sync }, new[] { Sync });
    }

    private static DFA MutualExclusion(IReadOnlyList<ReplicatedModuleInstance> replicas)
    {
        var free = new State("free", Marking.Marked);
        var edges = new List<Transition>();
        foreach (var replica in replicas)
        {
            var held = new State(replica.InstanceName);
            edges.Add((free, replica.EventMap.Map(Start), held));
            edges.Add((held, replica.EventMap.Map(Finish), free));
        }
        return new DFA(edges, free, "one fixture");
    }

    /// <summary>Checks both directions of renaming, including the fixed shared event and every state marker.</summary>
    [Fact]
    public void RenameAutomaton_PreservesStructureAndFixesSharedEvents()
    {
        var template = Workstation();
        var plant = template.Plant;
        var copy = plant.RenameAutomaton(7, template.SharedEvents);
        Assert.Equal(7, copy.InstanceIndex);
        Assert.Equal("machine_7", copy.Automaton.Name);
        Assert.Equal(copy.StateMap[plant.InitialState], copy.Automaton.InitialState);
        Assert.Same(Sync, Assert.Single(copy.EventMap.SharedEvents));
        Assert.Same(Sync, copy.EventMap.Map(Sync));
        foreach (var e in plant.Events)
        {
            Assert.True(copy.EventMap.TryMap(e, out var image));
            Assert.Equal(e == Sync ? "synchronize" : $"{e}_7", image.ToString());
            Assert.Equal(e.Controllability, image.Controllability);
            Assert.True(copy.EventMap.TryReverseMap(image, out var original));
            Assert.Equal(e, original);
        }
        foreach (var state in plant.States)
        {
            Assert.Equal($"{state}_7", copy.StateMap[state].ToString());
            Assert.Equal(state.Marking, copy.StateMap[state].Marking);
        }
        Assert.True(AreAutomataIsomorphic(plant, copy.Automaton, copy.EventMap));
        Assert.False(AreAutomataIsomorphic(plant, copy.Automaton));
        Assert.False(AreAutomataIsomorphic(plant, copy.Automaton, plant.RenameAutomaton(2).EventMap));
        Assert.False(copy.EventMap.TryMap(copy.EventMap.Map(Start), out _));
        Assert.False(copy.EventMap.TryReverseMap(Start, out _));
        Assert.Throws<KeyNotFoundException>(() => copy.EventMap.Map(copy.EventMap.Map(Start)));
    }

    /// <summary>Distinguishes reachable structure from language equivalence and ignores disconnected states.</summary>
    [Fact]
    public void Isomorphism_RequiresMarkingAndABijectionInBothDirections()
    {
        var a = new State("a", Marking.Marked);
        var b = new State("b", Marking.Marked);
        var c = new State("c");
        var loop = new DFA(new Transition[] { (a, Start, a) }, a, "loop");
        var extra = new DFA(new Transition[] { (b, Start, b), (c, Start, c) }, b, "extra");
        var cycle = new DFA(new Transition[] { (a, Start, b), (b, Start, a) }, a, "cycle");
        var changed = new DFA(new Transition[] { (c, Start, c) }, c, "unmarked");
        Assert.True(AreAutomataIsomorphic(loop, extra));
        Assert.True(loop.IsMarkedLanguageEquivalent(cycle));
        Assert.False(AreAutomataIsomorphic(loop, cycle));
        Assert.False(AreAutomataIsomorphic(cycle, loop));
        Assert.False(AreAutomataIsomorphic(loop, changed));

        var custom = cycle.RenameAutomaton(3, eventRenamer: (e, _) => e,
            stateRenamer: (s, i) => new State($"{i}:{s}", s.Marking), name: "custom");
        Assert.Equal("custom", custom.Automaton.Name);
        Assert.Equal("3:a", custom.Automaton.InitialState.ToString());
        Assert.True(AreAutomataIsomorphic(cycle, custom.Automaton));
    }

    /// <summary>Checks that no processing events are exposed when the initial interface is already sufficient.</summary>
    [Fact]
    public void Workstation_InterlockAndHiddenUncontrollableStepsNeedNoEnlargement()
    {
        var template = Workstation();
        var result = VerifyAndPrepareTemplate(template);
        Assert.True(result.IsReplicable, result.DiagnosticSummary);
        Assert.True(result.IsLocallyControllable);
        Assert.True(result.IsLocallyNonblocking);
        Assert.True(result.SatisfiesObserverProperty);
        Assert.True(result.SatisfiesLocalControlConsistency);
        Assert.True(result.SatisfiesOutputControlConsistency);
        Assert.Empty(result.AddedHighLevelEvents);
        Assert.True(template.HighLevelEvents.ToHashSet().SetEquals(result.EffectiveHighLevelEvents));
        Assert.Equal(2L, result.HighLevelAbstraction.Size);
        Assert.Contains(Override, result.LocalSupervisor.Events);
        Assert.DoesNotContain(result.LocalSupervisor.Transitions, t => t.Trigger == Override);
        Assert.DoesNotContain(Advance, result.HighLevelAbstraction.Events);
    }

    /// <summary>Exposes a hidden departure that loses the marked idle state, without introducing split labels.</summary>
    [Fact]
    public void ObserverEnlargement_UsesOnlyOriginalEvents()
    {
        var idle = new State("idle", Marking.Marked);
        var moving = new State("moving");
        var agv = new DFA(new Transition[] { (idle, Advance, moving), (moving, Finish, idle) }, idle, "AGV");
        var template = new ReplicableModuleTemplate("AGV", agv, new[] { Finish });
        var original = VerifyAndPrepareTemplate(template, enforceObserverAndConsistency: false);
        Assert.False(original.SatisfiesObserverProperty);
        Assert.True(original.SatisfiesLocalControlConsistency);
        Assert.False(original.IsReplicable);
        Assert.Empty(original.AddedHighLevelEvents);

        var refined = VerifyAndPrepareTemplate(template);
        Assert.True(refined.IsReplicable, refined.DiagnosticSummary);
        Assert.Equal(Advance, Assert.Single(refined.AddedHighLevelEvents));
        Assert.Equal(Finish, Assert.Single(template.HighLevelEvents));
        Assert.True(AreAutomataIsomorphic(agv, refined.HighLevelAbstraction));
        Assert.True(refined.LocalSupervisor.ObserverPropertyVerify(refined.EffectiveHighLevelEvents.ToArray(), out _));
    }

    /// <summary>Checks the LCC alternative-path condition independently of the stronger OCC path restriction.</summary>
    /// <param name="alternative">Whether an uncontrollable path can replace the operator's hidden override.</param>
    /// <remarks>Both versions have the same visible behavior and satisfy the observer property.</remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Consistency_EnlargesOnlyWhenTheRequestedConditionFails(bool alternative)
    {
        var idle = new State("idle", Marking.Marked);
        var busy = new State("busy");
        var ready = new State("ready");
        var edges = new List<Transition> { (idle, Start, busy), (busy, Override, ready), (ready, Finish, idle) };
        if (alternative) edges.Add((busy, Advance, ready));
        var template = new ReplicableModuleTemplate("buffer", new DFA(edges, idle, "buffer"), new[] { Start, Finish });
        var check = VerifyAndPrepareTemplate(template, false);
        Assert.True(check.SatisfiesObserverProperty);
        Assert.Equal(alternative, check.SatisfiesLocalControlConsistency);
        Assert.False(check.SatisfiesOutputControlConsistency);
        Assert.Equal(alternative, check.IsReplicable);
        Assert.False(VerifyAndPrepareTemplate(template, false, true).IsReplicable);

        var lcc = VerifyAndPrepareTemplate(template);
        Assert.True(lcc.IsReplicable, lcc.DiagnosticSummary);
        if (alternative) Assert.Empty(lcc.AddedHighLevelEvents);
        else Assert.Equal(Override, Assert.Single(lcc.AddedHighLevelEvents));

        var occ = VerifyAndPrepareTemplate(template, requireOutputControlConsistency: true);
        Assert.True(occ.IsReplicable, occ.DiagnosticSummary);
        Assert.True(occ.SatisfiesOutputControlConsistency);
        Assert.Contains(Override, occ.AddedHighLevelEvents);
        Assert.True(occ.AddedHighLevelEvents.All(template.Plant.Events.Contains));
    }

    /// <summary>Checks reuse of one private-event map across every automaton, including disabled events.</summary>
    [Fact]
    public void ReplicateTemplate_RenamesEachPrivateSymbolExactlyOncePerModule()
    {
        var template = Workstation();
        var verified = VerifyAndPrepareTemplate(template);
        var calls = new HashSet<(AbstractEvent, int)>();
        var replicas = ReplicateTemplate(verified, 4, (e, index) =>
        {
            Assert.NotEqual(Sync, e);
            Assert.True(calls.Add((e, index)));
            return new Event($"cell{index}:{e}", e.Controllability);
        });
        Assert.Equal(Enumerable.Range(1, 4), replicas.Select(r => r.InstanceIndex));
        var seen = new HashSet<AbstractEvent>();
        foreach (var r in replicas)
        {
            var map = r.EventMap;
            Assert.Equal($"cell_{r.InstanceIndex}", r.InstanceName);
            Assert.Same(Sync, map.Map(Sync));
            Assert.True(AreAutomataIsomorphic(template.Plant, r.Plant, map));
            Assert.True(AreAutomataIsomorphic(template.LocalSpecification, r.LocalSpecification, map));
            Assert.True(AreAutomataIsomorphic(verified.LocalSupervisor, r.LocalSupervisor, map));
            Assert.True(AreAutomataIsomorphic(verified.HighLevelAbstraction, r.HighLevelAbstraction, map));
            Assert.True(r.HighLevelEvents.ToHashSet().SetEquals(verified.EffectiveHighLevelEvents.Select(map.Map)));
            Assert.Contains(map.Map(Override), r.LocalSupervisor.Events);
            foreach (var e in r.Plant.Events.Except(template.SharedEvents)) Assert.True(seen.Add(e));
        }
        Assert.Equal(seen.Count, calls.Count);
    }

    /// <summary>Compares the complete hierarchical closed loop to an independent flat monolithic supervisor.</summary>
    /// <param name="count">Number of machines contending for a single fixture.</param>
    /// <remarks>Both generated and marked language equality are required, not just matching state counts.</remarks>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void MutualExclusion_MatchesFlatSynthesis(int count)
    {
        var result = SynthesizeReplicableHierarchicalControl(Workstation(), count, MutualExclusion);
        Assert.True(result.IsGloballyConsistentByReplication, result.DiagnosticSummary);
        Assert.True(result.ArePrivateAlphabetsDisjoint);
        Assert.True(result.IsHighLevelControllable);
        Assert.True(result.IsHighLevelNonblocking);

        var replicas = result.Replicas;
        var plants = replicas.Select(r => r.Plant).ToArray();
        var specifications = replicas.Select(r => r.LocalSpecification).Append(result.HighLevelSpecification);
        var flat = DFA.MonolithicSupervisor(plants, specifications, nonBlocking: true);
        var closed = DFA.ParallelComposition(plants.Concat(replicas.Select(r => r.LocalSupervisor))
            .Append(result.HighLevelCoordinator));
        Assert.True(closed.IsControllable(plants));
        Assert.False(closed.FindConflictWitness(out _));
        Assert.True(closed.IsGeneratedLanguageEquivalent(flat, out var generated), string.Join(", ", generated));
        Assert.True(closed.IsMarkedLanguageEquivalent(flat, out var marked), string.Join(", ", marked));

        var first = replicas[0].EventMap;
        Assert.True(closed.TryStep(closed.InitialState, first.Map(Start), out var busy));
        Assert.False(closed.TryStep(busy, replicas[1].EventMap.Map(Start), out _));
        Assert.False(closed.TryStep(busy, first.Map(Override), out _));
        Assert.True(closed.TryStep(busy, first.Map(Advance), out _));
    }

    /// <summary>Coordinates long processing chains through two-state abstractions without a flat product.</summary>
    /// <param name="count">Number of independent processing chains sharing the fixture.</param>
    /// <remarks>State counts bound the actual coordination problem without a hardware-dependent timing threshold.</remarks>
    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    public void Scale_OnlyTheTwoStateInterfacesEnterTheProduct(int count)
    {
        var result = SynthesizeReplicableHierarchicalControl(Workstation(30), count, MutualExclusion);
        Assert.True(result.IsGloballyConsistentByReplication, result.DiagnosticSummary);
        Assert.Equal(count, result.ReplicaCount);
        Assert.All(result.Replicas, replica =>
        {
            Assert.Equal(32L, replica.Plant.Size);
            Assert.Equal(2L, replica.HighLevelAbstraction.Size);
        });
        Assert.Equal(1L << count, result.ComposedHighLevelPlant.Size);
        Assert.Equal(count + 1L, result.HighLevelCoordinator.Size);
    }

    /// <summary>Detects collisions even when they occur only in hidden private events.</summary>
    [Fact]
    public void PrivateCollision_IsReportedWithoutRejectingIndividualIsomorphisms()
    {
        var result = SynthesizeReplicableHierarchicalControl(Workstation(), 2, MutualExclusion,
            eventRenamer: (e, i) => e == Advance ? e : new Event($"{e}_{i}", e.Controllability));
        Assert.True(result.TemplateVerification.IsReplicable);
        Assert.True(result.IsHighLevelControllable);
        Assert.True(result.IsHighLevelNonblocking);
        Assert.False(result.ArePrivateAlphabetsDisjoint);
        Assert.False(result.IsGloballyConsistentByReplication);
    }

    /// <summary>Rejects nonpositive family sizes before requesting a coordination requirement.</summary>
    /// <param name="count">An invalid number of replicas.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonpositiveReplicaCountsAreRejected(int count)
    {
        var template = Workstation();
        var verified = VerifyAndPrepareTemplate(template);
        Assert.Throws<ArgumentOutOfRangeException>(() => ReplicateTemplate(verified, count));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SynthesizeReplicableHierarchicalControl(template, count, MutualExclusion));
    }

    /// <summary>Rejects missing inputs, unknown interface events and builders that return no specification.</summary>
    [Fact]
    public void RequiredInputsAreValidated()
    {
        var template = Workstation();
        var plant = template.Plant;
        Assert.Throws<ArgumentNullException>(() => ReplicableHierarchicalControlAlgorithms.RenameAutomaton(null!, 1));
        Assert.Throws<ArgumentNullException>(() => AreAutomataIsomorphic(null!, plant));
        Assert.Throws<ArgumentNullException>(() => AreAutomataIsomorphic(plant, null!));
        Assert.Throws<ArgumentNullException>(() => new ReplicableModuleTemplate("cell", null!, new[] { Start }));
        Assert.Throws<ArgumentNullException>(() => new ReplicableModuleTemplate("cell", plant, null!));
        Assert.Throws<ArgumentException>(() => new ReplicableModuleTemplate("cell", plant,
            new[] { new Event("unknown", Controllability.Controllable) }));
        Assert.Throws<ArgumentNullException>(() => VerifyAndPrepareTemplate(null!));
        Assert.Throws<ArgumentNullException>(() => ReplicateTemplate(null!, 1));
        Assert.Throws<ArgumentNullException>(() => SynthesizeReplicableHierarchicalControl(null!, 1, MutualExclusion));
        Assert.Throws<ArgumentNullException>(() => SynthesizeReplicableHierarchicalControl(template, 1, null!));
        Assert.Throws<InvalidOperationException>(() => SynthesizeReplicableHierarchicalControl(template, 1, _ => null!));
    }

    /// <summary>Rejects null images, noninjective maps and changes to marking or controllability.</summary>
    [Fact]
    public void InvalidRenamersAreRejected()
    {
        var plant = Workstation().Plant;
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1, eventRenamer: (_, _) => null!));
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1, stateRenamer: (_, _) => null!));
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1,
            eventRenamer: (e, _) => new Event("same", e.Controllability)));
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1,
            stateRenamer: (s, _) => new State("same", s.Marking)));
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1,
            eventRenamer: (e, _) => new Event(e.ToString(), Controllability.Controllable)));
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1, stateRenamer: (s, _) => s.ToMarked));
        Assert.Throws<ArgumentException>(() => plant.RenameAutomaton(1, new[] { Sync },
            eventRenamer: (e, _) => e == Start ? Sync : e));
    }

    /// <summary>Rejects a trimmed plant that disables an uncontrollable transition into a blocking state.</summary>
    [Fact]
    public void TrimmingAloneDoesNotGuaranteeControllability()
    {
        var idle = new State("idle", Marking.Marked);
        var fault = new State("fault");
        var plant = new DFA(new Transition[] { (idle, Advance, fault) }, idle, "faulty");
        var template = new ReplicableModuleTemplate("cell", plant, new[] { Advance });
        var verified = VerifyAndPrepareTemplate(template);
        Assert.True(verified.IsLocallyNonblocking);
        Assert.False(verified.IsLocallyControllable);
        Assert.False(verified.IsReplicable);
        Assert.Contains(Advance, verified.HighLevelAbstraction.Events);
        Assert.Empty(verified.HighLevelAbstraction.Transitions);
        var replica = Assert.Single(ReplicateTemplate(verified, 1));
        Assert.Null(replica.LocalSpecification);
        Assert.Contains(replica.EventMap.Map(Advance), replica.HighLevelAbstraction.Events);
    }

    /// <summary>Ensures a zero-state supervisor is never reported as a successful nonblocking implementation.</summary>
    [Fact]
    public void NoReachableMarker_ProducesAnEmptyUnreplicableSupervisor()
    {
        var q = new State("unmarked");
        var plant = new DFA(new Transition[] { (q, Start, q) }, q, "no marker");
        var verified = VerifyAndPrepareTemplate(new ReplicableModuleTemplate("cell", plant, new[] { Start }));
        Assert.False(verified.IsReplicable);
        Assert.False(verified.IsLocallyNonblocking);
        Assert.Equal(0L, verified.HighLevelAbstraction.Size);
        var replica = Assert.Single(ReplicateTemplate(verified, 1));
        Assert.Equal(0L, replica.LocalSupervisor.Size);
        Assert.True(AreAutomataIsomorphic(verified.LocalSupervisor, replica.LocalSupervisor, replica.EventMap));
    }
}
