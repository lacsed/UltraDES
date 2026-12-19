#nullable enable
using UltraDES.PetriNets;
using Xunit;
using M = UltraDES.PetriNets.Marking;
using T = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Checks McMillan–Esparza unfolding structure and configuration queries.</summary>
/// <remarks>Tests the cut-off and completeness conditions of Esparza, Römer and Vogler (2002).</remarks>
[Trait("Area", "PetriBehaviour")]
public sealed class PetriUnfoldingTests
{
    private static FiniteCompletePrefix CheckAgainstGraph(PetriNet net, M initial)
    {
        var graph = net.ReachabilityGraph(initial);
        var prefix = net.BuildFiniteCompletePrefix(new UnfoldingOptions { InitialMarking = initial });
        Assert.True(prefix.IsComplete);
        var markings = prefix.ReachableMarkings().ToArray();
        Assert.Equal(graph.MarkingCount, markings.Length);
        Assert.True(graph.Markings.ToHashSet().SetEquals(markings));
        foreach (var target in graph.Markings)
        {
            Assert.True(prefix.IsMarkingReachable(target, out var path));
            Assert.True(target.Equals(net.Fire(initial, path)));
        }
        foreach (var e in prefix.Events)
        {
            Assert.Same(e, e.LocalConfiguration.Last());
            Assert.True(e.LocalMarking.Equals(net.Fire(initial, e.LocalConfiguration.Select(x => x.Transition))));
            Assert.All(e.PreConditions, c => Assert.Contains(e, c.PostEvents));
            Assert.All(e.PostConditions, c => Assert.Same(e, c.PreEvent));
            if (!e.IsCutOff) continue;
            Assert.True(e.LocalMarking.Equals(e.CorrespondingEvent?.LocalMarking ?? initial));
            Assert.All(e.PostConditions, c => Assert.Empty(c.PostEvents));
        }
        bool hasDeadlock = prefix.HasDeadlock(out var dead, out var witness);
        Assert.Equal(graph.Markings.Any(m => graph.Enabled(m).Count == 0), hasDeadlock);
        if (hasDeadlock)
        {
            Assert.NotNull(dead);
            Assert.Empty(net.EnabledTransitions(dead));
            Assert.True(dead.Equals(net.Fire(initial, witness)));
        }
        else
        {
            Assert.Null(dead);
            Assert.Empty(witness);
        }
        return prefix;
    }

    /// <summary>The two linearizations of a diamond share both event occurrences.</summary>
    [Fact]
    public void DiamondHasTwoConcurrentEventsAndFourCuts()
    {
        var a = new Place("a");
        var b = new Place("b");
        var x = new Place("x");
        var y = new Place("y");
        var left = new T("left");
        var right = new T("right");
        var net = new PetriNet(new[]
        {
            new Arc(b, right), new Arc(right, y), new Arc(a, left), new Arc(left, x)
        }, "Diamond");
        var initial = M.Of((a, 1), (b, 1));
        var prefix = CheckAgainstGraph(net, initial);
        Assert.Equal(2, prefix.InitialConditions.Count);
        Assert.Equal(4, prefix.Conditions.Count);
        Assert.Equal(2, prefix.Events.Count);
        Assert.Empty(prefix.CutOffEvents);
        var first = prefix.Events[0];
        var second = prefix.Events[1];
        Assert.True(first.IsConcurrentWith(second));
        Assert.True(second.IsConcurrentWith(first));
        Assert.False(first.IsConcurrentWith(first));
        Assert.False(first.IsInConflictWith(second));
        Assert.True(first.PostConditions[0].IsConcurrentWith(second.PostConditions[0]));
        Assert.True(first.PreConditions[0].IsCausalPredecessorOf(first));
        Assert.True(first.IsCausalPredecessorOf(first.PostConditions[0]));
        Assert.All(prefix.Events, e => Assert.Equal(1, e.LocalConfigurationSize));
        Assert.True(prefix.IsMarkingReachable(M.Of((x, 1), (y, 1)), out var path));
        Assert.Equal(new[] { left, right }, path);
        Assert.True(prefix.IsMarkingReachable(initial, out var empty));
        Assert.Empty(empty);
    }

    /// <summary>A return to the initial marking is cut off without a corresponding event.</summary>
    [Fact]
    public void CycleTerminatesAtInitialCutWithoutFalseDeadlock()
    {
        var p = new Place("p");
        var q = new Place("q");
        var go = new T("go");
        var back = new T("back");
        var net = new PetriNet(new[]
        {
            new Arc(p, go), new Arc(go, q), new Arc(q, back), new Arc(back, p)
        }, "Cycle");
        var prefix = CheckAgainstGraph(net, M.Of((p, 1)));
        var cut = Assert.Single(prefix.CutOffEvents);
        Assert.Null(cut.CorrespondingEvent);
        Assert.Equal(back, cut.Transition);
        Assert.Equal(2, cut.LocalConfigurationSize);
        Assert.True(prefix.Events[0].IsCausalPredecessorOf(cut));
        Assert.False(cut.IsCausalPredecessorOf(prefix.Events[0]));
        Assert.False(prefix.HasDeadlock(out _, out _));
    }

    /// <summary>Conflict on a semaphore is inherited by later events and the resulting conditions.</summary>
    [Fact]
    public void MutualExclusionPrecludesSimultaneousCriticalSections()
    {
        var free = new Place("free");
        var a = new Place("critical-a");
        var b = new Place("critical-b");
        var enterA = new T("enter-a");
        var enterB = new T("enter-b");
        var exitA = new T("exit-a");
        var exitB = new T("exit-b");
        var net = new PetriNet(new[]
        {
            new Arc(free, enterA), new Arc(enterA, a), new Arc(a, exitA), new Arc(exitA, free),
            new Arc(free, enterB), new Arc(enterB, b), new Arc(b, exitB), new Arc(exitB, free)
        }, "Mutex");
        var prefix = CheckAgainstGraph(net, M.Of((free, 1)));
        var choices = Assert.Single(prefix.InitialConditions).PostEvents;
        Assert.True(choices[0].IsInConflictWith(choices[1]));
        Assert.False(choices[0].IsConcurrentWith(choices[1]));
        Assert.Equal(2, prefix.CutOffEvents.Count);
        Assert.True(prefix.CutOffEvents[0].IsInConflictWith(prefix.CutOffEvents[1]));
        Assert.True(choices[0].PostConditions[0].IsInConflictWith(choices[1].PostConditions[0]));
        Assert.False(prefix.HasDeadlock(out _, out _));
        Assert.False(prefix.IsMarkingReachable(M.Of((a, 1), (b, 1)), out var witness));
        Assert.Empty(witness);
    }

    /// <summary>A synchronizing join uses the union of its causal histories, counting their shared fork once.</summary>
    [Fact]
    public void ForkJoinDeadlockHasValidLinearization()
    {
        var start = new Place("start");
        var a = new Place("a");
        var b = new Place("b");
        var x = new Place("x");
        var y = new Place("y");
        var fork = new T("fork");
        var left = new T("left");
        var right = new T("right");
        var join = new T("join");
        var net = new PetriNet(new[]
        {
            new Arc(start, fork), new Arc(fork, a), new Arc(fork, b),
            new Arc(a, left), new Arc(left, x), new Arc(b, right), new Arc(right, y),
            new Arc(x, join), new Arc(y, join)
        }, "Fork and join");
        var initial = M.Of((start, 1));
        var prefix = CheckAgainstGraph(net, initial);
        Assert.Equal(4, prefix.Events.Count);
        var last = prefix.Events.Last();
        Assert.Equal(4, last.LocalConfigurationSize);
        Assert.Equal(2, last.PreConditions.Count);
        Assert.True(prefix.HasDeadlock(out var dead, out var witness));
        Assert.NotNull(dead);
        Assert.True(dead.Equals(net.Fire(initial, witness)));
        Assert.True(dead.Equals(M.Of()));
        Assert.Equal(new[] { fork, left, right, join }, witness);
    }

    /// <summary>The earlier transition multiset wins a tie, even when listed last in the input arcs.</summary>
    [Fact]
    public void EqualSizeChoicesUseOrdinalTransitionOrderAndExpandOnlyTheRepresentative()
    {
        var p = new Place("p");
        var q = new Place("q");
        var a = new T("a");
        var z = new T("z");
        var finish = new T("finish");
        var net = new PetriNet(new[]
        {
            new Arc(p, z), new Arc(z, q), new Arc(p, a), new Arc(a, q), new Arc(q, finish)
        }, "Same effect");
        var prefix = CheckAgainstGraph(net, M.Of((p, 1)));
        var cut = Assert.Single(prefix.CutOffEvents);
        Assert.Equal(z, cut.Transition);
        Assert.Same(prefix.Events[0], cut.CorrespondingEvent);
        Assert.Equal(a, prefix.Events[0].Transition);
        Assert.Equal(new[] { a, z, finish }, prefix.Events.Select(e => e.Transition));
    }

    /// <summary>Serializing independent jobs on a lock produces equal Parikh vectors but distinct Foata forms.</summary>
    [Fact]
    public void FoataLayersBreakParikhTies()
    {
        var resource = new Place("resource");
        var x = new Place("x");
        var y = new Place("y");
        var a = new T("a");
        var b = new T("b");
        var net = new PetriNet(new[]
        {
            new Arc(x, a), new Arc(resource, a), new Arc(a, resource),
            new Arc(y, b), new Arc(resource, b), new Arc(b, resource)
        }, "Serialized jobs");
        var prefix = CheckAgainstGraph(net, M.Of((resource, 1), (x, 1), (y, 1)));
        var cut = Assert.Single(prefix.CutOffEvents);
        Assert.NotNull(cut.CorrespondingEvent);
        Assert.Equal(new[] { b, a }, cut.LocalConfiguration.Select(e => e.Transition));
        Assert.Equal(new[] { a, b }, cut.CorrespondingEvent.LocalConfiguration.Select(e => e.Transition));
        Assert.True(cut.IsInConflictWith(cut.CorrespondingEvent));
    }

    /// <summary>A transition cannot synchronize conditions from incompatible alternatives or successive cuts.</summary>
    [Fact]
    public void ExtensionsRequirePairwiseConcurrentConditions()
    {
        var p = new Place("p");
        var q = new Place("q");
        var r = new Place("r");
        var a = new T("a");
        var b = new T("b");
        var together = new T("together");
        var successive = new T("successive");
        var net = new PetriNet(new[]
        {
            new Arc(p, a), new Arc(a, q), new Arc(p, b), new Arc(b, r),
            new Arc(q, together), new Arc(r, together), new Arc(p, successive), new Arc(q, successive)
        }, "Incompatible presets");
        var prefix = CheckAgainstGraph(net, M.Of((p, 1)));
        Assert.Equal(new[] { a, b }, prefix.Events.Select(e => e.Transition));
        Assert.False(prefix.IsMarkingReachable(M.Of(), out _));
    }

    /// <summary>Concurrent outputs can violate safety even when each local configuration is safe.</summary>
    [Fact]
    public void IndependentProducersOfTheSamePlaceAreUnsafe()
    {
        var p = new Place("p");
        var q = new Place("q");
        var output = new Place("shared");
        var a = new T("a");
        var b = new T("b");
        var net = new PetriNet(new[]
        {
            new Arc(p, a), new Arc(a, output), new Arc(q, b), new Arc(b, output)
        }, "Unsafe parallel outputs");
        Assert.Throws<InvalidOperationException>(() => net.BuildFiniteCompletePrefix(
            new UnfoldingOptions { InitialMarking = M.Of((p, 1), (q, 1)) }));
    }

    /// <summary>Rejects initial, sequential and unconditional token accumulation.</summary>
    [Fact]
    public void UnsafeInitialAndReachableMarkingsAreRejected()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new T("move");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, q) }, "Move");
        foreach (var initial in new[] { M.Of((p, 2)), M.Of().Update(p, null), M.Of((p, 1), (q, 1)) })
            Assert.Throws<InvalidOperationException>(() => net.BuildFiniteCompletePrefix(
                new UnfoldingOptions { InitialMarking = initial }));
        var source = new PetriNet(new[] { new Arc(t, q) }, "Generator");
        Assert.Throws<InvalidOperationException>(() => source.BuildFiniteCompletePrefix());
    }

    /// <summary>Even a zero-weight arc or an unreachable non-unit arc violates ordinariness.</summary>
    /// <param name="weight">An invalid arc multiplicity.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void RejectsNonOrdinaryArcs(int weight)
    {
        var net = new PetriNet(new[] { new Arc(new Place("p"), new T("t"), (uint)weight) }, "Weighted");
        Assert.Throws<InvalidOperationException>(() => net.BuildFiniteCompletePrefix());
    }

    /// <summary>A limit is binding only if possible extensions remain, and a frontier is not a deadlock.</summary>
    [Fact]
    public void EventLimitDoesNotCreateSpuriousDeadlocks()
    {
        var p = new Place("p");
        var net = new PetriNet(new[] { new Arc(p, new T("eat")) }, "Limit");
        var options = new UnfoldingOptions { InitialMarking = M.Of((p, 1)), MaxEvents = 0 };
        var partial = net.BuildFiniteCompletePrefix(options);
        Assert.False(partial.IsComplete);
        Assert.Empty(partial.Events);
        Assert.False(partial.HasDeadlock(out _, out _));
        Assert.False(partial.IsMarkingReachable(M.Of(), out _));
        options.MaxEvents = 1;
        Assert.True(net.BuildFiniteCompletePrefix(options).IsComplete);
        options.MaxEvents = -1;
        Assert.Throws<ArgumentOutOfRangeException>(() => net.BuildFiniteCompletePrefix(options));
        var empty = net.BuildFiniteCompletePrefix();
        Assert.True(empty.IsComplete);
        Assert.True(empty.HasDeadlock(out var dead, out var path));
        Assert.NotNull(dead);
        Assert.Empty(path);
        Assert.Throws<ArgumentNullException>(() => empty.IsMarkingReachable(null!, out _));
    }
}
