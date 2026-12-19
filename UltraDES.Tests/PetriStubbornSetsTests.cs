#nullable enable
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using M = UltraDES.PetriNets.Marking;
using T = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Checks Valmari's strong stubborn sets against explicit reachability graphs.</summary>
/// <remarks>Exercises the deadlock and visibility conditions of Valmari (1990, 1998).</remarks>
[Trait("Area", "PetriBehaviour")]
public sealed class PetriStubbornSetsTests
{
    private static void CheckDeadlocks(PetriNet net, M initial)
    {
        var full = net.ReachabilityGraph(initial);
        var expected = full.Markings.Where(m => full.Enabled(m).Count == 0).ToHashSet();
        var actual = net.FindDeadlocksReduced(new StubbornSetOptions { InitialMarking = initial });
        Assert.Equal(expected.Count, actual.Count);
        Assert.True(expected.SetEquals(actual));
    }

    /// <summary>Each independent one-shot process contributes one reduced edge instead of doubling the states.</summary>
    /// <param name="count">The number of independent processes.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    public void IndependentProcessesReduceHypercubeToPath(int count)
    {
        var inputs = Enumerable.Range(0, count).Select(i => new Place($"ready{i}")).ToArray();
        var arcs = inputs.SelectMany((p, i) =>
        {
            var step = new T($"run{i}");
            return new[] { new Arc(p, step), new Arc(step, new Place($"done{i}")) };
        });
        var net = new PetriNet(arcs, "Independent");
        var initial = new M(inputs.Select(p => (p, 1u)));
        var full = net.ReachabilityGraph(initial);
        var reduced = net.BuildReducedReachabilityGraph(options: new StubbornSetOptions { InitialMarking = initial });
        Assert.Equal(1 << count, full.MarkingCount);
        Assert.Equal(count + 1, reduced.ExploredStateCount);
        Assert.Equal(count, reduced.ExploredEdgeCount);
        Assert.False(reduced.FullSpaceTruncated);
        Assert.Equal(full.Markings.Last(), Assert.Single(reduced.DeadlockMarkings));
        foreach (var (source, step, target) in reduced.Edges)
            Assert.Equal(target, net.Fire(source, step));
    }

    /// <summary>A disabled competitor pulls in the producer of its deficient weighted input.</summary>
    [Fact]
    public void ClosureFollowsDisabledCompetitorToWeightedProducer()
    {
        var shared = new Place("shared");
        var spare = new Place("spare");
        var buffer = new Place("buffer");
        var unrelated = new Place("unrelated");
        var a = new T("a");
        var b = new T("b");
        var c = new T("c");
        var d = new T("d");
        var net = new PetriNet(new[]
        {
            new Arc(shared, a), new Arc(shared, b), new Arc(buffer, b, 3),
            new Arc(spare, c), new Arc(c, buffer, 2), new Arc(unrelated, d)
        }, "Weighted choice");
        var initial = M.Of((shared, 1), (buffer, 1), (spare, 1), (unrelated, 1));
        Assert.Equal(new[] { a, b, c }, net.ComputeStubbornSet(initial));
        Assert.Empty(net.ComputeStubbornSet(M.Of()));
        var result = net.BuildReducedReachabilityGraph(options: new StubbornSetOptions { InitialMarking = initial });
        Assert.Equal(2, result.DeadlockMarkings.Count);
        Assert.DoesNotContain(result.Edges, e => e.Source.Equals(initial) && e.Transition == b);
        CheckDeadlocks(net, initial);
    }

    /// <summary>Opposite resource acquisition orders permit a circular wait; a common order prevents it.</summary>
    /// <param name="opposite">Whether the second process takes the right resource first.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResourceAllocationPreservesPreciselyTheDeadlocks(bool opposite)
    {
        var left = new Place("left");
        var right = new Place("right");
        var ready = new[] { new Place("ready0"), new Place("ready1") };
        var arcs = new List<Arc>();
        for (int i = 0; i < 2; i++)
        {
            bool reversed = i == 1 && opposite;
            var wait = new Place($"wait{i}");
            var take = new T($"take{i}");
            var finish = new T($"finish{i}");
            arcs.AddRange(new[]
            {
                new Arc(ready[i], take), new Arc(reversed ? right : left, take), new Arc(take, wait),
                new Arc(wait, finish), new Arc(reversed ? left : right, finish),
                new Arc(finish, left), new Arc(finish, right), new Arc(finish, ready[i])
            });
        }
        var net = new PetriNet(arcs, "Resources");
        var initial = M.Of((left, 1), (right, 1), (ready[0], 1), (ready[1], 1));
        CheckDeadlocks(net, initial);
        var deadlocks = net.FindDeadlocksReduced(new StubbornSetOptions { InitialMarking = initial });
        if (opposite) Assert.Single(deadlocks);
        else Assert.Empty(deadlocks);
    }

    /// <summary>Exact equality observes implicit zeros, and the initial state needs no firing witness.</summary>
    [Fact]
    public void SafetyTargetPreservesIntermediateMarkingSkippedInDeadlockMode()
    {
        var p = new Place("p");
        var q = new Place("q");
        var a = new T("a");
        var b = new T("b");
        var net = new PetriNet(new[] { new Arc(p, a), new Arc(q, b) }, "Two consumers");
        var target = M.Of((p, 1));
        var options = new StubbornSetOptions { InitialMarking = M.Of((p, 1), (q, 1)), TargetMarking = target };
        var reduced = net.BuildReducedReachabilityGraph(options: options);
        Assert.DoesNotContain(reduced.States, m => m.Equals(target));
        var exact = net.BuildReducedReachabilityGraph(StubbornSetMode.SafetyTarget, options);
        Assert.True(exact.TargetReached);
        Assert.Equal(b, Assert.Single(exact.TargetWitness));
        Assert.True(target.Equals(net.Fire(options.InitialMarking, exact.TargetWitness)));
        options.TargetMarking = options.InitialMarking;
        var initial = net.BuildReducedReachabilityGraph(StubbornSetMode.SafetyTarget, options);
        Assert.True(initial.TargetReached);
        Assert.Empty(initial.TargetWitness);
        options.TargetMarking = M.Of((q, 2));
        var absent = net.BuildReducedReachabilityGraph(StubbornSetMode.SafetyTarget, options);
        Assert.False(absent.TargetReached);
        Assert.Empty(absent.TargetWitness);
    }

    /// <summary>A selected self-loop must not hide independent steps leading to a place threshold.</summary>
    [Fact]
    public void CycleProvisoAndCoverabilityProduceReplayableWitness()
    {
        var clock = new Place("clock");
        var p = new Place("p");
        var q = new Place("q");
        var goal = new Place("goal");
        var tick = new T("a-tick");
        var move = new T("b-move");
        var finish = new T("c-finish");
        var other = new Place("other");
        var skip = new T("d-skip");
        var net = new PetriNet(new[]
        {
            new Arc(clock, tick), new Arc(tick, clock), new Arc(p, move), new Arc(move, q),
            new Arc(q, finish), new Arc(finish, goal, 3), new Arc(other, skip)
        }, "Ignored cycle");
        var options = new StubbornSetOptions
        {
            InitialMarking = M.Of((clock, 1), (p, 1), (other, 1)), TargetMarking = M.Of((goal, 2)), CoverTarget = true
        };
        var result = net.BuildReducedReachabilityGraph(StubbornSetMode.SafetyTarget, options);
        Assert.True(result.TargetReached);
        Assert.Equal(new[] { move, finish }, result.TargetWitness);
        Assert.Equal(3u, net.Fire(options.InitialMarking, result.TargetWitness)[goal]);
        Assert.Contains(result.Edges, e => e.Source.Equals(options.InitialMarking) && e.Transition == skip);
        options.CoverTarget = false;
        Assert.False(net.BuildReducedReachabilityGraph(StubbornSetMode.SafetyTarget, options).TargetReached);
    }

    /// <summary>Limits distinguish unexamined successors from genuine deadlocks, including at the exact limit.</summary>
    [Fact]
    public void TruncationNeverInventsDeadlocks()
    {
        var p = new Place("p");
        var net = new PetriNet(new[] { new Arc(p, new T("consume")) }, "Limit");
        var options = new StubbornSetOptions { InitialMarking = M.Of((p, 2)), MaxStates = 2 };
        var result = net.BuildReducedReachabilityGraph(options: options);
        Assert.True(result.FullSpaceTruncated);
        Assert.Equal(2, result.ExploredStateCount);
        Assert.Single(result.Edges);
        Assert.Empty(result.DeadlockMarkings);
        Assert.Throws<StateSpaceLimitExceededException>(() => net.FindDeadlocksReduced(options));
        options.MaxStates = 3;
        Assert.Single(net.FindDeadlocksReduced(options));
        Assert.Single(net.FindDeadlocksReduced());
    }

    /// <summary>Invalid limits, modes and non-finite markings are rejected.</summary>
    [Fact]
    public void InvalidArgumentsAreRejected()
    {
        var p = new Place("p");
        var net = new PetriNet(new[] { new Arc(p, new T("consume")) }, "Validation");
        var omega = M.Of().Update(p, null);
        Assert.Throws<ArgumentNullException>(() => net.ComputeStubbornSet(null!));
        Assert.Throws<ArgumentException>(() => net.ComputeStubbornSet(omega));
        Assert.Throws<ArgumentException>(() => net.ComputeStubbornSet(M.Of(), StubbornSetMode.SafetyTarget, omega));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.BuildReducedReachabilityGraph((StubbornSetMode)42));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.FindDeadlocksReduced(new StubbornSetOptions { MaxStates = 0 }));
    }
}
