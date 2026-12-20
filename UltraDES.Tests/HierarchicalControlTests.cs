using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static UltraDES.HierarchicalControlAlgorithms;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Exercises reporting, consistency witnesses and hierarchical synthesis on small explicit plants.</summary>
/// <remarks>The reference definitions and bibliography are given in <see cref="HierarchicalControlAlgorithms"/>.</remarks>
[Trait("Area", "HierarchicalControl")]
public class HierarchicalControlTests
{
    private static readonly AbstractEvent Start = new Event("start", Controllability.Controllable);
    private static readonly AbstractEvent Reset = new Event("reset", Controllability.Controllable);
    private static readonly AbstractEvent Finish = new Event("finish", Controllability.Uncontrollable);
    private static readonly AbstractEvent Tick = new Event("tick", Controllability.Uncontrollable);
    private static readonly AbstractEvent Hidden = new Event("hidden", Controllability.Controllable);

    private static DFA Loops(params AbstractEvent[] alphabet)
    {
        var state = new State("idle", Marking.Marked);
        return new DFA(alphabet.Select(e => new Transition(state, e, state)), state, "loops");
    }

    /// <summary>Checks that extending a projection preserves the original snapshot and removes duplicates.</summary>
    /// <remarks>Silence is represented by a failed lookup, not an output symbol.</remarks>
    [Fact]
    public void NaturalProjectionIsImmutableAndErasesUnlistedInputs()
    {
        var events = new List<AbstractEvent> { Start, Start };
        var map = ReporterMap.NaturalProjection(events);
        events.Clear();
        Assert.True(map.IsNaturalProjection);
        Assert.Equal(Start, Assert.Single(map.HighLevelAlphabet));
        Assert.True(map.TryMap(Start, out var report));
        Assert.Same(Start, report);
        Assert.False(map.TryMap(Finish, out var silent));
        Assert.Null(silent);

        var extended = map.WithAdditionalHighLevelEvents(new[] { Finish, Start });
        Assert.True(map.IsSilent(Finish));
        Assert.False(extended.IsSilent(Finish));
        Assert.True(extended.IsNaturalProjection);
        Assert.Equal(2, extended.EventMap.Count);
    }

    /// <summary>Checks that a many-to-one reporter retains both branches and takes silent closures.</summary>
    /// <remarks>Only one branch is initially marked after the shared report.</remarks>
    [Fact]
    public void RelabelingDeterminizesTheUnionOfReportedBehaviors()
    {
        var idle = new State("idle");
        var left = new State("left", Marking.Marked);
        var right = new State("right");
        var ready = new State("ready");
        var begin = new Event("begin", Controllability.Controllable);
        var plant = new DFA(new Transition[]
        {
            (idle, Start, left), (idle, Reset, right), (right, Hidden, ready),
            (ready, Hidden, right), (left, Tick, idle), (ready, Finish, left)
        }, idle, "branches");
        var entries = new Dictionary<AbstractEvent, AbstractEvent>
        {
            [Start] = begin, [Reset] = begin, [Hidden] = Epsilon.EpsilonEvent, [Tick] = Tick, [Finish] = Finish
        };
        var reporter = ReporterMap.FromEventMap(entries);
        entries.Clear();
        Assert.False(reporter.IsNaturalProjection);
        Assert.True(reporter.IsSilent(Hidden));
        Assert.True(reporter.HighLevelAlphabet.ToHashSet().SetEquals(new AbstractEvent[] { begin, Tick, Finish }));
        var extended = reporter.WithAdditionalHighLevelEvents(new[] { Start, Hidden });
        Assert.Equal(begin, extended.EventMap[Start]);
        Assert.Equal(Hidden, extended.EventMap[Hidden]);

        var image = plant.BuildHighLevelPlant(reporter, "reports");
        Assert.Equal("reports", image.Name);
        Assert.Single(image.Transitions, t => t.Origin == image.InitialState);
        Assert.Equal((true, false), RunWord(image));
        Assert.Equal((true, true), RunWord(image, begin));
        Assert.Equal((true, false), RunWord(image, begin, Tick));
        Assert.Equal((true, true), RunWord(image, begin, Finish));
        Assert.False(RunWord(image, begin, Finish, Finish).defined);
        Assert.False(RunWord(image, Start).defined);
    }

    /// <summary>Checks state outputs on an idle/busy cycle with a report at each entry.</summary>
    /// <remarks>In the Zhong and Wonham (1990) model, entry reports precede further plant behavior.</remarks>
    [Fact]
    public void VocalizationRequiresTheReportBeforeMarkingOrMovingAgain()
    {
        var idle = new State("idle", Marking.Marked);
        var busy = new State("busy");
        var plant = new DFA(new Transition[] { (idle, Start, busy), (busy, Finish, idle) }, idle, "machine");
        var result = plant.VocalizeByStates(new Dictionary<AbstractState, AbstractEvent>
        {
            [busy] = Reset, [idle] = Tick
        }, "vocal");
        var vocal = result.VocalizedPlant;
        Assert.Equal("vocal", vocal.Name);
        Assert.Equal(4, vocal.Size);
        Assert.True(result.ReporterMap.IsSilent(Start));
        Assert.True(result.HighLevelAlphabet.ToHashSet().SetEquals(new[] { Reset, Tick }));
        Assert.False(RunWord(vocal, Start, Finish).defined);
        Assert.Equal((true, false), RunWord(vocal, Start, Reset, Finish));
        Assert.Equal((true, true), RunWord(vocal, Start, Reset, Finish, Tick));
        Assert.True(AreLanguageEquivalent(plant, vocal.Projection(result.HighLevelAlphabet)));
        Assert.Equal((true, true), RunWord(result.HighLevelPlant));
        Assert.Equal((true, false), RunWord(result.HighLevelPlant, Reset));
        Assert.Equal((true, true), RunWord(result.HighLevelPlant, Reset, Tick));
        Assert.False(RunWord(result.HighLevelPlant, Tick).defined);
    }

    /// <summary>Checks both conditions on a purely uncontrollable silent approach to a report.</summary>
    /// <remarks>There should be no witness or repair recommendation.</remarks>
    [Fact]
    public void UncontrollableSilentPathSatisfiesBothConditions()
    {
        var idle = new State("idle", Marking.Marked);
        var ready = new State("ready");
        var plant = new DFA(new Transition[] { (idle, Tick, ready), (ready, Finish, idle) }, idle, "safe");
        var high = new[] { Finish };
        foreach (var result in new[] { plant.VerifyOutputControlConsistency(high), plant.VerifyLocalControlConsistency(high) })
        {
            Assert.True(result.IsConsistent);
            Assert.Null(result.ViolatingState);
            Assert.Empty(result.SilentTrace);
            Assert.Null(result.TriggeringHighLevelEvent);
            Assert.Null(result.BlockingControllableEvent);
            Assert.Empty(result.SuggestedEventsToPromote);
        }
        Assert.Equal(Finish, Assert.Single(plant.EnforceOutputControlConsistency(high)));
        Assert.Equal(Finish, Assert.Single(plant.EnforceLocalControlConsistency(high)));
    }

    /// <summary>Checks the complete counterexample from a noninitial boundary and the resulting repair.</summary>
    /// <param name="local">True to exercise LCC, false to exercise OCC.</param>
    /// <remarks>The direct report at the initial state cannot provide an alternative at the second boundary.</remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WitnessStartsAtTheCorrectBoundaryAndPromotesOnlyControllableInputs(bool local)
    {
        var initial = new State("initial", Marking.Marked);
        var boundary = new State("boundary");
        var middle = new State("middle");
        var waiting = new State("waiting");
        var ready = new State("ready");
        var plant = new DFA(new Transition[]
        {
            (initial, Finish, initial), (initial, Start, boundary), (boundary, Hidden, middle),
            (middle, Tick, waiting), (waiting, Reset, ready), (ready, Finish, initial)
        }, initial, "boundary");
        var high = new[] { Start, Finish };
        var result = local ? plant.VerifyLocalControlConsistency(high) : plant.VerifyOutputControlConsistency(high);
        Assert.False(result.IsConsistent);
        Assert.Equal(local ? "LCC" : "OCC", result.PropertyName);
        Assert.Equal(boundary, result.ViolatingState);
        Assert.Equal(new[] { Hidden, Tick, Reset }, result.SilentTrace);
        Assert.Equal(Finish, result.TriggeringHighLevelEvent);
        Assert.Equal(Hidden, result.BlockingControllableEvent);
        Assert.Equal(new[] { Hidden, Reset }, result.SuggestedEventsToPromote);
        Assert.Contains(result.PropertyName, result.DiagnosticMessage);

        var fixedAlphabet = local ? plant.EnforceLocalControlConsistency(high) : plant.EnforceOutputControlConsistency(high);
        Assert.True(fixedAlphabet.ToHashSet().SetEquals(new[] { Start, Finish, Hidden, Reset }));
        Assert.True(plant.VerifyOutputControlConsistency(fixedAlphabet).IsConsistent);
        Assert.True(plant.VerifyLocalControlConsistency(fixedAlphabet).IsConsistent);
    }

    /// <summary>Demonstrates that LCC is strictly weaker than OCC on a controllable silent cycle.</summary>
    /// <remarks>The empty path enables the same output as the cycle, so only OCC fails.</remarks>
    [Fact]
    public void ControllableSilentCycleFailsOccButPassesLcc()
    {
        var plant = Loops(Hidden, Finish);
        var high = new[] { Finish };
        var occ = plant.VerifyOutputControlConsistency(high);
        Assert.False(occ.IsConsistent);
        Assert.Equal(plant.InitialState, occ.ViolatingState);
        Assert.Equal(Hidden, Assert.Single(occ.SilentTrace));
        Assert.True(plant.VerifyLocalControlConsistency(high).IsConsistent);
        Assert.Equal(Finish, Assert.Single(plant.EnforceLocalControlConsistency(high)));
        Assert.Contains(Hidden, plant.EnforceOutputControlConsistency(high));
        var result = plant.ComputeConsistentAbstraction(high);
        Assert.True(result.SatisfiesLCC);
        Assert.False(result.SatisfiesOCC);
        Assert.Empty(result.AddedEvents);
    }

    /// <summary>Checks that LCC compares reported labels and waits for longer uncontrollable alternatives.</summary>
    /// <remarks>Different low-level transitions may realize a single uncontrollable output.</remarks>
    [Fact]
    public void CustomReporterUsesOutputControllabilityAndMatchesAlternativesByReport()
    {
        var initial = new State("initial", Marking.Marked);
        var shortPath = new State("short");
        var middle = new State("middle");
        var longPath = new State("long");
        var alarm = new Event("alarm", Controllability.Uncontrollable);
        var plant = new DFA(new Transition[]
        {
            (initial, Hidden, shortPath), (shortPath, Start, initial),
            (initial, Tick, middle), (middle, Tick, longPath), (longPath, Finish, initial)
        }, initial, "alternatives");
        var map = ReporterMap.FromEventMap(new Dictionary<AbstractEvent, AbstractEvent>
        {
            [Start] = alarm, [Finish] = alarm
        });
        var occ = plant.VerifyOutputControlConsistency(map);
        Assert.False(occ.IsConsistent);
        Assert.Equal(alarm, occ.TriggeringHighLevelEvent);
        Assert.Equal(Hidden, Assert.Single(occ.SilentTrace));
        Assert.True(plant.VerifyLocalControlConsistency(map).IsConsistent);

        var distinct = ReporterMap.FromEventMap(new Dictionary<AbstractEvent, AbstractEvent>
        {
            [Start] = alarm, [Finish] = Finish
        });
        var failure = plant.VerifyLocalControlConsistency(distinct);
        Assert.False(failure.IsConsistent);
        Assert.Equal(alarm, failure.TriggeringHighLevelEvent);
        Assert.Equal(Hidden, Assert.Single(failure.SilentTrace));
    }

    /// <summary>Checks that both the observer and the selected control condition hold on the final alphabet.</summary>
    /// <param name="criterion">The control condition to require.</param>
    /// <remarks>One hidden choice loses a visible reset; a different hidden input controls completion.</remarks>
    [Theory]
    [InlineData(HierarchicalConsistencyCriterion.LocalControlConsistency)]
    [InlineData(HierarchicalConsistencyCriterion.OutputControlConsistency)]
    public void ConsistentAbstractionRepairsBothProperties(HierarchicalConsistencyCriterion criterion)
    {
        var initial = new State("initial");
        var active = new State("active");
        var done = new State("done", Marking.Marked);
        var stopped = new State("stopped", Marking.Marked);
        var plant = new DFA(new Transition[]
        {
            (initial, Start, active), (active, Finish, done), (done, Reset, initial),
            (done, Hidden, stopped), (stopped, Tick, stopped)
        }, initial, "observer");
        var high = new[] { Finish, Reset };
        Assert.False(plant.ObserverPropertyVerify(high, out _));
        Assert.False(plant.VerifyLocalControlConsistency(high).IsConsistent);
        var result = plant.ComputeConsistentAbstraction(high, criterion);
        Assert.Same(plant, result.LowLevelPlant);
        Assert.True(result.AddedEvents.ToHashSet().SetEquals(new[] { Hidden, Start }));
        Assert.True(result.SatisfiesObserverProperty);
        Assert.True(result.SatisfiesOCC);
        Assert.True(result.SatisfiesLCC);
        Assert.True(plant.ObserverPropertyVerify(result.HighLevelAlphabet.ToArray(), out _));
        Assert.True(plant.VerifyOutputControlConsistency(result.ReporterMap).IsConsistent);
        Assert.True(plant.VerifyLocalControlConsistency(result.ReporterMap).IsConsistent);
        Assert.True(AreLanguageEquivalent(plant.Projection(Tick), result.HighLevelPlant));
    }

    /// <summary>Checks that control refinement can invalidate an initially valid observer.</summary>
    /// <remarks>After Start becomes visible, Tick can silently disable it and must also be exposed.</remarks>
    [Fact]
    public void OccEnforcementRechecksTheObserver()
    {
        var idle = new State("idle");
        var active = new State("active");
        var done = new State("done", Marking.Marked);
        var plant = new DFA(new Transition[]
        {
            (idle, Start, active), (idle, Tick, active), (active, Finish, done)
        }, idle, "recheck");
        var high = new[] { Finish };
        Assert.True(plant.ObserverPropertyVerify(high, out _));
        var occOnly = plant.EnforceOutputControlConsistency(high);
        Assert.False(plant.ObserverPropertyVerify(occOnly.ToArray(), out _));
        var result = plant.ComputeConsistentAbstraction(high, HierarchicalConsistencyCriterion.OutputControlConsistency);
        Assert.True(result.AddedEvents.ToHashSet().SetEquals(new[] { Start, Tick }));
        Assert.True(result.SatisfiesObserverProperty);
        Assert.True(result.SatisfiesOCC);
    }

    /// <summary>Compares a two-level controller with monolithic synthesis on the original machine.</summary>
    /// <remarks>The specification requires a reset between consecutive starts and ignores hidden ticks.</remarks>
    [Fact]
    public void TwoLevelSynthesisMatchesTheMonolithicClosedLoop()
    {
        var idle = new State("idle", Marking.Marked);
        var busy = new State("busy");
        var plant = new DFA(new Transition[]
        {
            (idle, Start, busy), (busy, Finish, idle), (idle, Reset, idle),
            (idle, Tick, idle), (busy, Tick, busy)
        }, idle, "machine");
        var allowed = new State("allowed", Marking.Marked);
        var locked = new State("locked", Marking.Marked);
        var spec = new DFA(new Transition[] { (allowed, Start, locked), (locked, Reset, allowed) }, allowed, "reset");
        var result = SynthesizeHierarchicalSupervisor(plant, spec, new[] { Start, Finish, Reset });
        var monolithic = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec });
        Assert.True(AreLanguageEquivalent(monolithic, result.ClosedLoopSystem));
        Assert.True(result.IsHierarchicallyConsistent, result.DiagnosticMessage);
        Assert.True(result.IsControllable);
        Assert.True(result.IsNonblocking);
        Assert.True(result.SatisfiesObserverProperty);
        Assert.True(result.SatisfiesOCC);
        Assert.True(result.SatisfiesLCC);
        Assert.Same(spec, result.HighLevelSpecification);
        Assert.DoesNotContain(Tick, result.HighLevelAlphabet);
        Assert.True(result.RefinedLowLevelSupervisor.Events.ToHashSet().SetEquals(plant.Events));
        Assert.True(AreLanguageEquivalent(result.ClosedLoopSystem, plant.ParallelCompositionWith(result.RefinedLowLevelSupervisor)));
        Assert.True(AreLanguageEquivalent(result.HighLevelSupervisor, result.ClosedLoopSystem.Projection(Tick)));
        Assert.False(RunWord(result.ClosedLoopSystem, Start, Finish, Start).defined);
        Assert.Equal((true, true), RunWord(result.ClosedLoopSystem, Start, Tick, Finish, Reset, Start, Finish));
    }

    /// <summary>Checks that disabling enforcement exposes a blocking low-level realization.</summary>
    /// <remarks>The projected marker masks a silent branch to an unmarked dead end.</remarks>
    [Fact]
    public void UnenforcedProjectionReportsBlockingIndependentlyOfLanguageEquality()
    {
        var idle = new State("idle", Marking.Marked);
        var dead = new State("dead");
        var plant = new DFA(new Transition[] { (idle, Hidden, dead), (idle, Finish, idle) }, idle, "blocking");
        var result = SynthesizeHierarchicalSupervisor(plant, Loops(Finish), new[] { Finish }, enforceConsistency: false);
        Assert.Equal(Finish, Assert.Single(result.HighLevelAlphabet));
        Assert.False(result.SatisfiesObserverProperty);
        Assert.True(result.IsHierarchicallyConsistent);
        Assert.True(result.IsControllable);
        Assert.False(result.IsNonblocking);
        Assert.True(RunWord(result.ClosedLoopSystem, Hidden).defined);
    }

    /// <summary>Checks that restrictions at both upper levels reach a three-level hierarchy's base.</summary>
    /// <remarks>The intermediate supervisor requires alternation; the top allows at most one start.</remarks>
    [Fact]
    public void ThreeLevelsRetainBothSpecificationsAtTheBase()
    {
        var plant = Loops(Start, Reset, Tick);
        var a = new State("a", Marking.Marked);
        var b = new State("b", Marking.Marked);
        var alternate = new DFA(new Transition[] { (a, Start, b), (b, Reset, a) }, a, "alternate");
        var once = new DFA(new Transition[] { (a, Start, b) }, a, "once");
        var result = SynthesizeMultiLevelHierarchicalSupervisor(plant,
            new[] { new[] { Start, Reset }, new[] { Start } }, new[] { alternate, once });
        Assert.Equal(2, result.Levels.Count);
        Assert.Same(result.Levels[1].HighLevelSupervisor, result.TopLevelSupervisor);
        Assert.Same(result.Levels[0].ClosedLoopSystem, result.BottomLevelClosedLoop);
        Assert.True(result.IsGloballyControllable);
        Assert.True(result.IsGloballyNonblocking);
        Assert.All(result.Levels, level =>
        {
            Assert.True(level.SatisfiesObserverProperty);
            Assert.True(level.SatisfiesLCC);
            Assert.True(level.IsHierarchicallyConsistent, level.DiagnosticMessage);
            Assert.True(level.IsControllable);
            Assert.True(level.IsNonblocking);
        });
        var closed = result.BottomLevelClosedLoop;
        Assert.False(RunWord(closed, Reset).defined);
        Assert.False(RunWord(closed, Start, Reset, Start).defined);
        Assert.Equal((true, true), RunWord(closed, Tick, Start, Tick, Reset, Tick));
        Assert.True(AreLanguageEquivalent(DFA.MonolithicSupervisor(new[] { plant }, new[] { alternate, once }), closed));
    }

    /// <summary>Checks the empty projection, including marking through the initial silent closure.</summary>
    /// <remarks>A transitionless unmarked state has no incident edge for the observer verifier.</remarks>
    [Fact]
    public void EmptyAlphabetAndIsolatedStatesAreSupported()
    {
        var empty = Array.Empty<AbstractEvent>();
        var map = ReporterMap.NaturalProjection(empty);
        var start = new State("start");
        var goal = new State("goal", Marking.Marked);
        var plant = new DFA(new Transition[] { (start, Hidden, goal) }, start, "silent");
        var image = plant.BuildHighLevelPlant(map);
        Assert.True(image.InitialState.IsMarked);
        Assert.Empty(image.Transitions);
        Assert.Empty(image.Events);
        var isolated = new DFA(Array.Empty<Transition>(), start, "isolated");
        var abstraction = isolated.ComputeConsistentAbstraction(empty);
        Assert.True(abstraction.SatisfiesObserverProperty);
        Assert.True(abstraction.SatisfiesOCC);
        Assert.True(abstraction.SatisfiesLCC);
        Assert.False(abstraction.HighLevelPlant.InitialState.IsMarked);
        Assert.Empty(abstraction.AddedEvents);

        var trivial = Loops();
        var synthesis = SynthesizeHierarchicalSupervisor(trivial, trivial, empty);
        Assert.True(synthesis.IsHierarchicallyConsistent);
        Assert.True(synthesis.IsControllable);
        Assert.True(synthesis.IsNonblocking);
        Assert.True(AreLanguageEquivalent(trivial, synthesis.ClosedLoopSystem));
    }

    /// <summary>Checks null arguments and malformed alphabets, maps and hierarchy descriptions.</summary>
    /// <remarks>Invalid inputs must fail before constructing an unintended projection or controller.</remarks>
    [Fact]
    public void InvalidArgumentsAreRejected()
    {
        var high = new[] { Start };
        var plant = Loops(Start);
        var map = ReporterMap.NaturalProjection(high);
        Assert.Throws<ArgumentNullException>(() => ReporterMap.NaturalProjection(null!));
        Assert.Throws<ArgumentNullException>(() => ReporterMap.FromEventMap(null!));
        Assert.Throws<ArgumentException>(() => ReporterMap.NaturalProjection(new AbstractEvent[] { null! }));
        Assert.Throws<ArgumentException>(() => ReporterMap.NaturalProjection(new[] { Epsilon.EpsilonEvent }));
        Assert.Throws<ArgumentNullException>(() => map.WithAdditionalHighLevelEvents(null!));
        Assert.Throws<ArgumentNullException>(() => map.IsSilent(null!));
        Assert.Throws<ArgumentNullException>(() => HierarchicalControlAlgorithms.BuildHighLevelPlant(null!, map));
        Assert.Throws<ArgumentNullException>(() => plant.BuildHighLevelPlant(null!));
        Assert.Throws<ArgumentNullException>(() => plant.VocalizeByStates(null!));
        Assert.Throws<ArgumentException>(() => plant.VocalizeByStates(
            new Dictionary<AbstractState, AbstractEvent> { [plant.InitialState] = Start }));
        Assert.Throws<ArgumentException>(() => plant.VocalizeByStates(
            new Dictionary<AbstractState, AbstractEvent> { [new State("unknown")] = Tick }));
        Assert.Throws<ArgumentNullException>(() => HierarchicalControlAlgorithms.VerifyOutputControlConsistency(null!, map));
        Assert.Throws<ArgumentNullException>(() => plant.VerifyLocalControlConsistency((ReporterMap)null!));
        Assert.Throws<ArgumentNullException>(() => plant.EnforceOutputControlConsistency(null!));
        Assert.Throws<ArgumentNullException>(() => plant.EnforceLocalControlConsistency(null!));
        Assert.Throws<ArgumentNullException>(() => plant.ComputeConsistentAbstraction(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            plant.ComputeConsistentAbstraction(high, (HierarchicalConsistencyCriterion)42));
        Assert.Throws<ArgumentNullException>(() => SynthesizeHierarchicalSupervisor(plant, null!, high));
        Assert.Throws<ArgumentException>(() => SynthesizeHierarchicalSupervisor(plant, Loops(Tick), high));
        Assert.Throws<ArgumentException>(() => SynthesizeMultiLevelHierarchicalSupervisor(
            plant, Array.Empty<IEnumerable<AbstractEvent>>(), Array.Empty<DFA>()));
        Assert.Throws<ArgumentException>(() => SynthesizeMultiLevelHierarchicalSupervisor(
            plant, new[] { high }, Array.Empty<DFA>()));
        Assert.Throws<ArgumentNullException>(() => SynthesizeMultiLevelHierarchicalSupervisor(
            plant, new[] { high }, new DFA[] { null! }));
    }
}
