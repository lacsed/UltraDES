#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Tests backward coverability, antichain pruning and concrete firing witnesses.</summary>
/// <remarks>
/// Compares backward search (Abdulla et al., LICS 1996) with forward Karp–Miller coverability
/// (1969) using monotone pruning (Reynier and Servais, 2013).
/// </remarks>
[Trait("Area", "PetriBackwardCoverability")]
public sealed class PetriBackwardCoverabilityTests
{
    private static void AssertMarking(PetriMarking expected, PetriMarking? actual)
    {
        // Marking equality treats missing places as zero, unlike dictionary enumeration.
        Assert.NotNull(actual);
        Assert.True(expected.Equals(actual), $"Expected '{expected}', got '{actual}'.");
    }

    private static void AssertWitness(PetriNet net, PetriMarking initial, PetriMarking target,
        BackwardCoverabilityResult result)
    {
        Assert.True(result.IsCoverable);
        AssertMarking(initial, result.InitialMarking);
        AssertMarking(target, result.Target);
        var current = initial;
        foreach (var transition in result.WitnessSequence)
        {
            Assert.Contains(transition, net.EnabledTransitions(current));
            current = net.Fire(current, transition);
        }
        AssertMarking(current, result.ReachedMarking);
        Assert.All(net.Places, p => Assert.True(current[p] >= target[p]));
        Assert.Contains(result.MinimalBasis, m => m <= result.InitialMarking);
    }

    private static void AssertNotCoverable(BackwardCoverabilityResult result)
    {
        Assert.False(result.IsCoverable);
        Assert.Null(result.ReachedMarking);
        Assert.Empty(result.WitnessSequence);
        Assert.DoesNotContain(result.MinimalBasis, m => m <= result.InitialMarking);
    }

    /// <summary>Initial surplus tokens are retained without expanding a predecessor.</summary>
    [Fact]
    public void InitialMarkingCoversSparseTargetWithoutFiring()
    {
        var p = new Place("p");
        var q = new Place("q");
        var move = new PetriTransition("move");
        var net = new PetriNet(new[] { new Arc(p, move), new Arc(move, q) }, "Move");
        var initial = PetriMarking.Of((p, 3), (q, 1));
        var target = PetriMarking.Of((new Place("p"), 2));

        var result = net.CheckCoverabilityBackward(initial, target);

        AssertWitness(net, initial, target, result);
        Assert.Empty(result.WitnessSequence);
        Assert.Equal(0, result.Iterations);
        AssertMarking(target, Assert.Single(result.MinimalBasis));
        AssertMarking(initial, result.ReachedMarking);
    }

    /// <summary>A weighted two-step path must be replayed in forward order and may overshoot the target.</summary>
    [Fact]
    public void BoundedPathReturnsOrderedWitnessAndExactReachedMarking()
    {
        var raw = new Place("raw");
        var work = new Place("work");
        var done = new Place("done");
        var start = new PetriTransition("start");
        var finish = new PetriTransition("finish");
        var net = new PetriNet(new[]
        {
            new Arc(raw, start, 2), new Arc(start, work, 3),
            new Arc(work, finish, 2), new Arc(finish, done, 5)
        }, "Batch");
        var initial = PetriMarking.Of((raw, 2));
        var target = PetriMarking.Of((work, 1), (done, 4));

        var result = net.CheckCoverabilityBackward(initial, target);

        AssertWitness(net, initial, target, result);
        Assert.Equal(new[] { start, finish }, result.WitnessSequence);
        AssertMarking(PetriMarking.Of((work, 1), (done, 5)), result.ReachedMarking);
        Assert.True(net.IsCoverableBackward(initial, target, out var witness));
        AssertMarking(net.Fire(initial, witness), result.ReachedMarking);
        Assert.False(net.IsCoverableBackward(target, out var fromZero));
        Assert.Empty(fromZero);
    }

    /// <summary>A pure source repeatedly replaces its own generator without losing witness ancestry.</summary>
    [Fact]
    public void UnboundedSourceFromZeroKeepsOneBasisElementAndAllWitnessSteps()
    {
        var stock = new Place("stock");
        var produce = new PetriTransition("produce");
        var net = new PetriNet(new[] { new Arc(produce, stock, 3) }, "Source");
        var target = PetriMarking.Of((stock, 100));
        var options = new BackwardCoverabilityOptions { MaxBasisSize = 1, MaxIterations = 34 };

        var result = net.CheckCoverabilityBackward(target, options);

        AssertWitness(net, PetriMarking.Of(), target, result);
        Assert.Equal(34, result.Iterations);
        Assert.Equal(34, result.WitnessSequence.Count);
        Assert.All(result.WitnessSequence, t => Assert.Same(produce, t));
        AssertMarking(PetriMarking.Of((stock, 102)), result.ReachedMarking);
        AssertMarking(PetriMarking.Of(), Assert.Single(result.MinimalBasis));
        Assert.True(net.IsCoverableBackward(target, out var witness));
        AssertMarking(net.Fire(PetriMarking.Of(), witness), result.ReachedMarking);
    }

    /// <summary>Even with zero net effect, a read-like loop requires its full weight before firing.</summary>
    [Fact]
    public void WeightedSelfLoopRequiresAllReadTokens()
    {
        var key = new Place("key");
        var stock = new Place("stock");
        var produce = new PetriTransition("produce");
        var net = new PetriNet(new[]
        {
            new Arc(key, produce, 3), new Arc(produce, key, 3), new Arc(produce, stock, 2)
        }, "Guarded source");
        var target = PetriMarking.Of((key, 1), (stock, 5));
        var insufficient = net.CheckCoverabilityBackward(PetriMarking.Of((key, 2)), target);

        AssertNotCoverable(insufficient);
        Assert.Equal(2, insufficient.BasisSize);
        Assert.Contains(insufficient.MinimalBasis, m => m == target);
        Assert.Contains(insufficient.MinimalBasis, m => m == PetriMarking.Of((key, 3)));
        var initial = PetriMarking.Of((key, 3));
        var result = net.CheckCoverabilityBackward(initial, target);
        AssertWitness(net, initial, target, result);
        AssertMarking(PetriMarking.Of((key, 3), (stock, 6)), result.ReachedMarking);
    }

    /// <summary>The two-state lock cannot put two tokens in the critical section, even with unbounded logging.</summary>
    /// <param name="withLog">Whether each entry also emits an independent log token.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MutualExclusionHasExactNegativeFixedPoint(bool withLog)
    {
        var free = new Place("free");
        var busy = new Place("busy");
        var log = new Place("log");
        var enter = new PetriTransition("enter");
        var leave = new PetriTransition("leave");
        var arcs = new List<Arc>
        {
            new Arc(free, enter), new Arc(enter, busy), new Arc(busy, leave), new Arc(leave, free)
        };
        if (withLog) arcs.Add(new Arc(enter, log));
        var net = new PetriNet(arcs, "Lock");
        var initial = PetriMarking.Of((free, 1));
        var target = PetriMarking.Of((busy, 2));

        var result = net.CheckCoverabilityBackward(initial, target);

        AssertNotCoverable(result);
        Assert.Equal(3, result.BasisSize);
        Assert.Equal(3, result.Iterations);
        Assert.Contains(result.MinimalBasis, m => m == target);
        Assert.Contains(result.MinimalBasis, m => m == PetriMarking.Of((busy, 1), (free, 1)));
        Assert.Contains(result.MinimalBasis, m => m == PetriMarking.Of((free, 2)));
        Assert.Equal(!withLog, net.MinimalCoverabilityGraph(initial).IsBounded);
    }

    /// <summary>Only the second incomparable generator is achievable, and its root is pruned before success.</summary>
    [Fact]
    public void UnionReportsTheGeneratorReachedByItsWitness()
    {
        var blocked = new Place("blocked");
        var stock = new Place("stock");
        var net = new PetriNet(new[]
        {
            new Arc(blocked, new PetriTransition("sink")), new Arc(new PetriTransition("source"), stock)
        }, "Union");
        var impossible = PetriMarking.Of((blocked, 1));
        var possible = PetriMarking.Of((stock, 3));
        var targets = new[] { impossible, PetriMarking.Of((stock, 5)), possible, possible };

        var result = net.CheckCoverabilityBackward(targets, new BackwardCoverabilityOptions { MaxBasisSize = 2 });

        AssertWitness(net, PetriMarking.Of(), possible, result);
        Assert.Equal(3, result.WitnessSequence.Count);
        AssertMarking(PetriMarking.Of(), Assert.Single(result.MinimalBasis));
        var immediate = net.CheckCoverabilityBackward(possible, targets);
        AssertWitness(net, possible, possible, immediate);
        Assert.Equal(0, immediate.Iterations);
        Assert.Equal(2, immediate.BasisSize);
    }

    /// <summary>A smaller predecessor suppresses a queued target without spending another iteration.</summary>
    [Fact]
    public void PrunedTargetsDoNotCountAgainstTheIterationLimit()
    {
        var p = new Place("p");
        var q = new Place("q");
        var move = new PetriTransition("move");
        var net = new PetriNet(new[] { new Arc(p, move), new Arc(move, q) }, "Move");
        var target = PetriMarking.Of((q, 1));
        var targets = new[] { target, PetriMarking.Of((p, 2)) };
        var options = new BackwardCoverabilityOptions { MaxIterations = 2, MaxBasisSize = 2 };

        var result = net.CheckCoverabilityBackward(targets, options);

        AssertNotCoverable(result);
        AssertMarking(target, result.Target);
        Assert.Equal(2, result.Iterations);
        Assert.Collection(result.MinimalBasis,
            m => AssertMarking(target, m),
            m => AssertMarking(PetriMarking.Of((p, 1)), m));
    }

    /// <summary>Insufficient budgets interrupt the decision instead of returning a false negative.</summary>
    [Fact]
    public void LimitsApplyToExpansionsAndLiveBasisIncludingSeeds()
    {
        var p = new Place("p");
        var q = new Place("q");
        var move = new PetriTransition("move");
        var net = new PetriNet(new[] { new Arc(p, move), new Arc(move, q) }, "Move");
        var initial = PetriMarking.Of((p, 2));
        var target = PetriMarking.Of((q, 2));
        var small = new BackwardCoverabilityOptions { MaxBasisSize = 1 };
        var shortSearch = new BackwardCoverabilityOptions { MaxIterations = 1 };

        Assert.Throws<InvalidOperationException>(() => net.CheckCoverabilityBackward(initial, target, shortSearch));
        Assert.Throws<InvalidOperationException>(() => net.CheckCoverabilityBackward(initial, target, small));
        Assert.Throws<InvalidOperationException>(() => net.CheckCoverabilityBackward(new[] { initial, target }, small));
        var exact = new BackwardCoverabilityOptions { MaxIterations = 2, MaxBasisSize = 3 };
        AssertWitness(net, initial, target, net.CheckCoverabilityBackward(initial, target, exact));
    }

    /// <summary>Invalid inputs cannot silently produce a decision by projection or omission.</summary>
    [Fact]
    public void InvalidMarkingsGeneratorsAndOptionsAreRejected()
    {
        var p = new Place("p");
        var net = new PetriNet(new[] { new Arc(p, new PetriTransition("consume")) }, "Sink");
        var target = PetriMarking.Of((p, 1));
        var omega = target.Update(p, null);
        var foreign = PetriMarking.Of((new Place("unknown"), 1));

        Assert.Throws<ArgumentNullException>(() => PetriBackwardCoverability.CheckCoverabilityBackward(null!, target: target));
        Assert.Throws<ArgumentNullException>(() => net.CheckCoverabilityBackward(target: null!));
        Assert.Throws<ArgumentNullException>(() => net.CheckCoverabilityBackward(targetBasis: null!));
        Assert.Throws<ArgumentNullException>(() => net.CheckCoverabilityBackward(m0: null!, target: target));
        Assert.Throws<ArgumentNullException>(() => net.CheckCoverabilityBackward(new PetriMarking[] { target, null! }));
        Assert.Throws<ArgumentException>(() => net.CheckCoverabilityBackward(Array.Empty<PetriMarking>()));
        Assert.Throws<ArgumentException>(() => net.CheckCoverabilityBackward(omega));
        Assert.Throws<ArgumentException>(() => net.CheckCoverabilityBackward(omega, target));
        Assert.Throws<ArgumentException>(() => net.CheckCoverabilityBackward(foreign));
        Assert.Throws<ArgumentException>(() => net.CheckCoverabilityBackward(foreign, target));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.CheckCoverabilityBackward(target,
            new BackwardCoverabilityOptions { MaxIterations = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.CheckCoverabilityBackward(target,
            new BackwardCoverabilityOptions { MaxBasisSize = -1 }));
    }

    /// <summary>Neither a large predecessor nor a concrete firing can wrap around to zero.</summary>
    [Fact]
    public void UnrepresentableBasisAndReplayMarkingsThrow()
    {
        var p = new Place("p");
        var q = new Place("q");
        var move = new PetriTransition("move");
        var net = new PetriNet(new[] { new Arc(p, move), new Arc(move, q) }, "Move");
        var target = PetriMarking.Of((p, uint.MaxValue), (q, 1));
        Assert.Throws<OverflowException>(() => net.CheckCoverabilityBackward(target));

        var source = new PetriTransition("source");
        var generate = new PetriNet(new[] { new Arc(source, p), new Arc(source, q) }, "Generate");
        var initial = PetriMarking.Of((p, uint.MaxValue));
        Assert.Throws<OverflowException>(() => generate.CheckCoverabilityBackward(initial, target));
    }

    /// <summary>Checks all small two-place demands against a forward graph and independently fires each witness.</summary>
    /// <param name="output">The return weight of the first transition, giving a lossy, conservative or growing cycle.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WeightedCyclesAgreeWithForwardCoverability(int output)
    {
        var p = new Place("p");
        var q = new Place("q");
        var forward = new PetriTransition("forward");
        var back = new PetriTransition("back");
        var net = new PetriNet(new[]
        {
            new Arc(p, forward, 2), new Arc(forward, q, (uint)output), new Arc(q, back), new Arc(back, p)
        }, "Cycle");
        var initial = PetriMarking.Of((p, 3));
        var graph = net.MinimalCoverabilityGraph(initial);

        for (uint x = 0; x <= 4; x++)
        for (uint y = 0; y <= 4; y++)
        {
            var target = PetriMarking.Of((p, x), (q, y));
            var result = net.CheckCoverabilityBackward(initial, target);
            Assert.Equal(graph.Covers(target), result.IsCoverable);
            if (result.IsCoverable) AssertWitness(net, initial, target, result);
            else AssertNotCoverable(result);

            for (int i = 0; i < result.BasisSize; i++)
            for (int j = 0; j < i; j++)
            {
                Assert.False(result.MinimalBasis[i] <= result.MinimalBasis[j]);
                Assert.False(result.MinimalBasis[j] <= result.MinimalBasis[i]);
            }
        }
    }
}
