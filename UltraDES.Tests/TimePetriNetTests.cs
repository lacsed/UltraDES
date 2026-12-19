#nullable enable
using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Checks strong firing semantics, canonical domains and state class graph queries.</summary>
/// <remarks>Examples exercise the state class construction of Berthomieu and Diaz (1991).</remarks>
[Trait("Area", "PetriNet")]
public class TimePetriNetTests
{
    private static StateClass After(StateClassGraph graph, StateClass source, PetriTransition transition) =>
        Assert.Single(graph.Edges, e => ReferenceEquals(e.Source, source) && e.Transition == transition).Target;

    private static void AssertDelay(StateClass state, PetriTransition transition, double earliest, double latest)
    {
        int index = state.EnabledTransitions.ToList().IndexOf(transition) + 1;
        Assert.True(index > 0);
        Assert.Equal(earliest, -state.Domain[0, index], 10);
        Assert.Equal(latest, state.Domain[index, 0]);
    }

    /// <summary>A shared token must be consumed before the later competitor can fire.</summary>
    [Fact]
    public void DisjointRace_OnlyEarlierTransitionCanFire()
    {
        var p = new Place("p");
        var lost = new Place("lost");
        var early = new PetriTransition("t1");
        var late = new PetriTransition("t2");
        var net = new PetriNet(new[] { new Arc(p, late), new Arc(late, lost), new Arc(p, early) }, "Race");
        var timed = new TimePetriNet(net, PetriMarking.Of((p, 1)), new Dictionary<PetriTransition, FiringInterval>
        {
            [early] = new(1, 2), [late] = new(3, 4)
        });

        var graph = timed.BuildStateClassGraph();
        Assert.Equal(new[] { early, late }, graph.InitialClass.EnabledTransitions);
        Assert.Equal(-1d, graph.InitialClass.Domain[1, 2]);
        Assert.Equal(3d, graph.InitialClass.Domain[2, 1]);
        Assert.Equal(early, Assert.Single(graph.Edges).Transition);
        Assert.True(graph.FiringSequenceIsFeasible(new[] { early }));
        Assert.False(graph.FiringSequenceIsFeasible(new[] { late }));
        Assert.False(graph.IsMarkingReachable(PetriMarking.Of((lost, 1)), out var missing));
        Assert.Empty(missing);
        Assert.True(graph.HasDeadlock(out var deadlock, out var witness));
        Assert.Equal(new[] { early }, witness);
        Assert.Empty(deadlock!.EnabledTransitions);
        Assert.Equal(1, deadlock.Domain.Dimension);
        Assert.Equal(0d, deadlock.Domain[0, 0]);
    }

    /// <summary>The latest competitor deadline constrains elapsed time even if the competitor is disabled.</summary>
    [Fact]
    public void OverlappingRace_BothOrdersRespectTheCompetitorDeadline()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var concurrent = new PetriTransition("t3");
        var net = new PetriNet(new[] { new Arc(p, t1), new Arc(p, t2), new Arc(q, concurrent) }, "Overlap");
        var graph = new TimePetriNet(net, PetriMarking.Of((p, 1), (q, 1)),
            new Dictionary<PetriTransition, FiringInterval>
            {
                [t1] = new(1, 4), [t2] = new(2, 3), [concurrent] = new(5, 7)
            }).BuildStateClassGraph();

        var first = After(graph, graph.InitialClass, t1);
        var second = After(graph, graph.InitialClass, t2);
        AssertDelay(first, concurrent, 2, 6); // t1 can wait at most 3, not 4.
        AssertDelay(second, concurrent, 2, 5);
        Assert.Equal(first.Marking, second.Marking);
        Assert.NotEqual(first, second);
        Assert.Same(After(graph, first, concurrent), After(graph, second, concurrent));
        Assert.Equal(4, graph.Classes.Count);
        Assert.Equal(3, graph.ReachableMarkings.Count);
        Assert.False(graph.FiringSequenceIsFeasible(new[] { t1, t2 }));
        Assert.False(graph.FiringSequenceIsFeasible(new[] { concurrent }));
    }

    /// <summary>Projection must preserve pairwise differences even when marginal intervals overlap.</summary>
    [Fact]
    public void PersistentClocks_KeepTheirRelativeOrderAfterAnUncertainDelay()
    {
        var p = new Place("p");
        var q = new Place("q");
        var r = new Place("r");
        var a = new PetriTransition("a");
        var b = new PetriTransition("b");
        var c = new PetriTransition("c");
        var net = new PetriNet(new[] { new Arc(p, a), new Arc(q, b), new Arc(r, c) }, "Correlation");
        var graph = new TimePetriNet(net, PetriMarking.Of((p, 1), (q, 1), (r, 1)),
            new Dictionary<PetriTransition, FiringInterval>
            {
                [a] = new(1, 4), [b] = new(5, 5), [c] = new(6, 6)
            }).BuildStateClassGraph();

        var residual = After(graph, graph.InitialClass, a);
        AssertDelay(residual, b, 1, 4);
        AssertDelay(residual, c, 2, 5);
        Assert.Equal(-1d, residual.Domain[1, 2]);
        Assert.Equal(1d, residual.Domain[2, 1]);
        Assert.False(graph.FiringSequenceIsFeasible(new[] { a, c }));
        Assert.True(graph.FiringSequenceIsFeasible(new[] { a, b, c }));
        AssertDelay(After(graph, residual, b), c, 1, 1);
    }

    /// <summary>A chain assigns fresh delays to its second stage and supplies replayable witnesses.</summary>
    [Fact]
    public void SequentialChain_ReachesEachMarkingAndReportsShortestWitnesses()
    {
        var start = new Place("start");
        var middle = new Place("middle");
        var end = new Place("end");
        var a = new PetriTransition("a");
        var b = new PetriTransition("b");
        var net = new PetriNet(new[]
        {
            new Arc(start, a), new Arc(a, middle), new Arc(middle, b), new Arc(b, end)
        }, "Chain");
        var initial = PetriMarking.Of((start, 1));
        var graph = new TimePetriNet(net, initial, new Dictionary<PetriTransition, FiringInterval>
        {
            [a] = new(1, 2), [b] = new(2, 3)
        }).BuildStateClassGraph();

        Assert.False(graph.IsTruncated);
        Assert.Equal(3, graph.ReachableMarkings.Count);
        AssertDelay(graph.InitialClass, a, 1, 2);
        AssertDelay(After(graph, graph.InitialClass, a), b, 2, 3);
        Assert.True(graph.IsMarkingReachable(initial, out var empty));
        Assert.Empty(empty);
        Assert.True(graph.FiringSequenceIsFeasible(empty));
        Assert.True(graph.IsMarkingReachable(PetriMarking.Of((middle, 1)), out var prefix));
        Assert.Equal(new[] { a }, prefix);
        Assert.True(graph.IsMarkingReachable(PetriMarking.Of((end, 1)), out var path));
        Assert.Equal(new[] { a, b }, path);
        Assert.True(graph.HasDeadlock(out var deadlock, out var witness));
        Assert.Equal(path, witness);
        Assert.True(graph.FiringSequenceIsFeasible(witness));
        Assert.Equal(deadlock!.Marking, net.Fire(initial, witness));
        Assert.False(graph.FiringSequenceIsFeasible(new[] { b, a }));
        Assert.False(graph.FiringSequenceIsFeasible(new[] { a, b, b }));
        Assert.False(graph.FiringSequenceIsFeasible(new[] { new PetriTransition("unknown") }));
    }

    /// <summary>Periods two and three return to a common class after six time units, in either tie order.</summary>
    [Fact]
    public void PeriodicLoops_DeduplicateCanonicalClassesAndPreserveTies()
    {
        var p = new Place("p");
        var q = new Place("q");
        var a = new PetriTransition("a");
        var b = new PetriTransition("b");
        var net = new PetriNet(new[]
        {
            new Arc(p, a), new Arc(a, p), new Arc(q, b), new Arc(b, q)
        }, "Periodic");
        var timed = new TimePetriNet(net, PetriMarking.Of((p, 1), (q, 1)),
            new Dictionary<PetriTransition, FiringInterval> { [a] = new(2, 2), [b] = new(3, 3) });
        var graph = timed.BuildStateClassGraph(new StateClassGraphOptions { MaxClasses = 6 });

        Assert.False(graph.IsTruncated);
        Assert.Single(graph.ReachableMarkings);
        Assert.Equal(6, graph.Classes.Count);
        Assert.Equal(7, graph.Edges.Count);
        var tie = After(graph, After(graph, After(graph, graph.InitialClass, a), b), a);
        AssertDelay(tie, a, 2, 2);
        AssertDelay(tie, b, 2, 2);
        Assert.Same(graph.InitialClass, After(graph, After(graph, tie, a), b));
        Assert.Same(graph.InitialClass, After(graph, After(graph, tie, b), a));
        Assert.True(graph.FiringSequenceIsFeasible(new[] { a, b, a, b, a, a, b }));
        Assert.False(graph.HasDeadlock(out var deadlock, out var witness));
        Assert.Null(deadlock);
        Assert.Empty(witness);
    }

    /// <summary>Self-firing and temporary loss of enabling reset clocks; independent clocks persist.</summary>
    [Fact]
    public void WeightedConflict_UsesIntermediateMarkingAndResetsEvenAStillEnabledFiring()
    {
        var p = new Place("p");
        var q = new Place("q");
        var loop = new PetriTransition("loop");
        var conflict = new PetriTransition("conflict");
        var independent = new PetriTransition("independent");
        var net = new PetriNet(new[]
        {
            new Arc(p, loop), new Arc(loop, p), new Arc(p, conflict, 2), new Arc(q, independent)
        }, "Re-enabling");
        var graph = new TimePetriNet(net, PetriMarking.Of((p, 2), (q, 1)),
            new Dictionary<PetriTransition, FiringInterval>
            {
                [loop] = new(2, 2), [conflict] = new(3, 4), [independent] = new(5, 6)
            }).BuildStateClassGraph();

        var next = After(graph, graph.InitialClass, loop);
        Assert.Equal(graph.InitialClass.Marking, next.Marking);
        AssertDelay(next, loop, 2, 2);
        AssertDelay(next, conflict, 3, 4);
        AssertDelay(next, independent, 3, 4);
        Assert.False(graph.FiringSequenceIsFeasible(new[] { loop, conflict }));
        Assert.True(graph.FiringSequenceIsFeasible(new[] { loop, loop, independent }));
        Assert.DoesNotContain(graph.Edges, e => e.Transition == conflict);
    }

    /// <summary>Two independent transitions without deadlines may fire in either order.</summary>
    [Fact]
    public void InfiniteUpperBounds_StayUnboundedWithoutNaN()
    {
        var p = new Place("p");
        var q = new Place("q");
        var a = new PetriTransition("a");
        var b = new PetriTransition("b");
        var net = new PetriNet(new[] { new Arc(p, a), new Arc(q, b) }, "Unbounded delays");
        var timed = new TimePetriNet(net, PetriMarking.Of((p, 1), (q, 1)),
            new Dictionary<PetriTransition, FiringInterval> { [a] = new(2, double.PositiveInfinity) });
        var graph = timed.BuildStateClassGraph();

        AssertDelay(graph.InitialClass, a, 2, double.PositiveInfinity);
        AssertDelay(graph.InitialClass, b, 0, double.PositiveInfinity);
        AssertDelay(After(graph, graph.InitialClass, b), a, 0, double.PositiveInfinity);
        Assert.True(graph.FiringSequenceIsFeasible(new[] { a, b }));
        Assert.True(graph.FiringSequenceIsFeasible(new[] { b, a }));
        foreach (var state in graph.Classes)
        {
            var d = state.Domain;
            Assert.True(d.IsConsistent);
            for (int i = 0; i < d.Dimension; i++)
            for (int j = 0; j < d.Dimension; j++)
                Assert.False(double.IsNaN(d[i, j]));
        }
    }

    /// <summary>Binary floating-point noise at a shared deadline must not exclude a firing order.</summary>
    [Fact]
    public void FractionalDelays_AllowBothSidesOfARoundedTie()
    {
        var p = new Place("p");
        var a = new PetriTransition("a");
        var b = new PetriTransition("b");
        var net = new PetriNet(new[] { new Arc(p, a), new Arc(p, b) }, "Tie");
        var timed = new TimePetriNet(net, PetriMarking.Of((p, 1)),
            new Dictionary<PetriTransition, FiringInterval> { [a] = new(0.1 + 0.2, 0.1 + 0.2), [b] = new(0.3, 0.3) });
        var graph = timed.BuildStateClassGraph();
        Assert.Same(After(graph, graph.InitialClass, a), After(graph, graph.InitialClass, b));
        Assert.Equal(2, graph.Classes.Count);
    }

    /// <summary>Class and token cutoffs bound a source transition without inventing a deadlock.</summary>
    [Fact]
    public void UnboundedProduction_TruncatesCleanlyAtEitherLimit()
    {
        var p = new Place("p");
        var produce = new PetriTransition("produce");
        var net = new PetriNet(new[] { new Arc(produce, p, 2) }, "Growth");
        var timed = new TimePetriNet(net, PetriMarking.Of());
        foreach (var options in new[]
        {
            new StateClassGraphOptions { MaxClasses = 3 },
            new StateClassGraphOptions { MaxTokensPerPlace = 4 }
        })
        {
            var graph = timed.BuildStateClassGraph(options);
            Assert.True(graph.IsTruncated);
            Assert.Equal(new uint?[] { 0, 2, 4 }, graph.ReachableMarkings.Select(m => m[p]));
            Assert.True(graph.IsMarkingReachable(PetriMarking.Of((p, 4)), out var witness));
            Assert.Equal(new[] { produce, produce }, witness);
            Assert.False(graph.FiringSequenceIsFeasible(new[] { produce, produce, produce }));
            Assert.False(graph.HasDeadlock(out _, out _));
        }

        var full = new TimePetriNet(net, PetriMarking.Of((p, uint.MaxValue)));
        var overflow = full.BuildStateClassGraph();
        Assert.True(overflow.IsTruncated);
        Assert.Single(overflow.Classes);
        Assert.Empty(overflow.Edges);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            timed.BuildStateClassGraph(new StateClassGraphOptions { MaxClasses = 0 }));
    }

    /// <summary>Canonicalization tightens indirect bounds and detects an inconsistent three-edge cycle.</summary>
    [Fact]
    public void MatrixClosure_TightensPathsAndRejectsNegativeCycles()
    {
        const double inf = double.PositiveInfinity;
        double[,] bounds = { { 0, -2, inf }, { 5, 0, -3 }, { 7, inf, 0 } };
        var domain = DifferenceBoundMatrix.Canonicalize(bounds);
        Assert.True(domain.IsConsistent);
        Assert.Equal(3, domain.Dimension);
        Assert.Equal(-5d, domain[0, 2]);
        Assert.Equal(4d, domain[1, 0]);
        Assert.Equal(5d, domain[2, 1]);
        Assert.Equal(inf, bounds[0, 2]);
        bounds[2, 0] = 4;
        Assert.False(DifferenceBoundMatrix.Canonicalize(bounds).IsConsistent);
        Assert.Equal(7d, domain[2, 0]);
        Assert.Throws<ArgumentException>(() => DifferenceBoundMatrix.Canonicalize(new double[1, 2]));
        Assert.Throws<ArgumentException>(() => DifferenceBoundMatrix.Canonicalize(new[,] { { double.NaN } }));
        Assert.Throws<ArgumentException>(() => DifferenceBoundMatrix.Canonicalize(new[,] { { -inf } }));
    }

    /// <summary>Equivalent fractional bounds yield a single dictionary key after canonicalization.</summary>
    [Fact]
    public void MatrixEquality_UsesTheSamePrecisionAsHashing()
    {
        var a = DifferenceBoundMatrix.Canonicalize(new[,] { { 0, -0.3 }, { 0.3, 0 } });
        var b = DifferenceBoundMatrix.Canonicalize(new[,] { { 0, -(0.1 + 0.2) }, { 0.1 + 0.2, 0 } });
        Assert.Equal(a, b);
        Assert.Single(new HashSet<DifferenceBoundMatrix> { a, b });
        Assert.NotEqual(a, DifferenceBoundMatrix.Canonicalize(new[,] { { 0, -0.3 }, { 0.3001, 0 } }));
    }

    /// <summary>Static intervals require a finite nonnegative lower bound and an ordered upper bound.</summary>
    /// <param name="earliest">The proposed earliest delay.</param>
    /// <param name="latest">The proposed latest delay.</param>
    [Theory]
    [InlineData(-1.0, 1.0)]
    [InlineData(1.0, 0.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(0.0, double.NaN)]
    [InlineData(double.PositiveInfinity, double.PositiveInfinity)]
    [InlineData(0.0, double.NegativeInfinity)]
    public void InvalidIntervals_AreRejected(double earliest, double latest)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FiringInterval(earliest, latest));
    }

    /// <summary>Snapshots prevent external mutation from invalidating graph keys or changing firing intervals.</summary>
    [Fact]
    public void Construction_SnapshotsInputsAndRejectsUnknownNodesAndOmega()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t) }, "Validation");
        var tokens = new Dictionary<Place, uint?> { [p] = 1 };
        var intervals = new Dictionary<PetriTransition, FiringInterval> { [t] = new(1, 2) };
        var timed = new TimePetriNet(net, new PetriMarking(tokens), intervals);
        intervals.Clear();
        tokens[p] = null;
        Assert.Same(net, timed.Net);
        Assert.Equal(1u, timed.InitialMarking[p]);
        Assert.Equal(new FiringInterval(1, 2), timed.Intervals[t]);
        AssertDelay(timed.BuildStateClassGraph().InitialClass, t, 1, 2);
        Assert.Throws<ArgumentException>(() => new TimePetriNet(net, new PetriMarking(tokens)));
        Assert.Throws<ArgumentException>(() => new TimePetriNet(net, PetriMarking.Of((new Place("other"), 1))));
        intervals.Add(new PetriTransition("unknown"), new FiringInterval(0, 1));
        Assert.Throws<ArgumentException>(() => new TimePetriNet(net, PetriMarking.Of(), intervals));
        Assert.Throws<ArgumentNullException>(() => new TimePetriNet(null!, PetriMarking.Of()));
        Assert.Throws<ArgumentNullException>(() => new TimePetriNet(net, null!));
    }

    /// <summary>An empty net has a single deadlocked class reached by the empty sequence.</summary>
    [Fact]
    public void InitialDeadlock_HasAnEmptyWitness()
    {
        var net = new PetriNet(Array.Empty<Arc>(), "Empty");
        var graph = new TimePetriNet(net, PetriMarking.Of()).BuildStateClassGraph();
        Assert.True(graph.HasDeadlock(out var deadlock, out var witness));
        Assert.Same(graph.InitialClass, deadlock);
        Assert.Empty(witness);
        Assert.True(graph.FiringSequenceIsFeasible(witness));
        Assert.Throws<ArgumentNullException>(() => graph.IsMarkingReachable(null!, out _));
        Assert.Throws<ArgumentNullException>(() => graph.FiringSequenceIsFeasible(null!));
    }
}
