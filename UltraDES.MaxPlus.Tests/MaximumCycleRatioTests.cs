using UltraDES.MaxPlus.Models;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>Checks direct cycle ratios, critical circuits and timed event graph cycle times.</summary>
/// <remarks>Uses Lawler (1976), Baccelli et al. (1992), §3.7, and Karp (1978) as references.</remarks>
public sealed class MaximumCycleRatioTests
{
    /// <summary>Checks a delayed feedback loop against the companion matrix.</summary>
    /// <param name="tokens">The initial marking of the feedback place.</param>
    /// <remarks>See Baccelli et al. (1992), §2.5.</remarks>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(37)]
    [InlineData(500)]
    public void SinglePlaceMatchesCompanionCycleTime(int tokens)
    {
        var teg = new TimedEventGraph(["t"], [new("loop", "t", "t", 17, tokens)]);
        var direct = teg.CycleTimeDirect();
        Assert.Equal(17.0 / tokens, direct.Value);
        Assert.True(direct.ApproximatelyEquals(teg.CycleTime()));
        Assert.Equal(0, Assert.Single(teg.ComputeMaximumCycleRatio().CriticalEdgeIndices));
    }

    /// <summary>Checks that neither space nor integer addition depends on the total marking.</summary>
    /// <remarks>The direct circuit formula is from Baccelli et al. (1992), §3.7.</remarks>
    [Fact]
    public void MarkingSumCanExceedInt32WithoutExpandingTheGraph()
    {
        var teg = new TimedEventGraph(["a", "b"],
            [new("ab", "a", "b", 2, int.MaxValue), new("ba", "b", "a", 4, int.MaxValue)]);
        Assert.Equal(3.0 / int.MaxValue, teg.CycleTimeDirect().Value);
    }

    /// <summary>Checks iterative reconstruction across a long chain of unmarked places.</summary>
    /// <remarks>Zero-delay dependencies follow Baccelli et al. (1992), §2.5.</remarks>
    [Fact]
    public void LongZeroTransitChainKeepsEveryArcOfTheCircuit()
    {
        const int n = 10_000;
        var edges = new CycleRatioEdge[n];
        for (var i = 0; i < n - 1; i++) edges[i] = new CycleRatioEdge(i, i + 1, 0, 0);
        edges[n - 1] = new CycleRatioEdge(n - 1, 0, 5, 2);
        var result = MaximumCycleRatio.Compute(n, edges);
        CheckWitness(edges, result, 2.5);
        Assert.Equal(n, result.CriticalCycle.Count);
    }

    /// <summary>Checks that input places and parallel internal places retain original indices.</summary>
    /// <remarks>Uses the place orientation of Baccelli et al. (1992), §2.5.</remarks>
    [Fact]
    public void CriticalPlacesIncludeUnmarkedArcsAndExcludeExternalInputs()
    {
        var teg = new TimedEventGraph(["b", "a", "c"],
            [new("input", "u", "a", 1000, 0), new("slow", "a", "b", 8, 0),
             new("fast", "a", "b", 2, 0), new("bc", "b", "c", 1, 0),
             new("ca", "c", "a", 4, 3), new("bb", "b", "b", 4, 1)],
            inputs: ["u"], outputs: ["c"]);

        var result = teg.ComputeMaximumCycleRatio();
        Assert.Equal(13.0 / 3, result.Ratio);
        Assert.Equal(new[] { 1, 3, 4 }, result.CriticalEdgeIndices.OrderBy(i => i));
        for (var i = 0; i < result.CriticalCycle.Count; i++)
        {
            var p = teg.Places[result.CriticalEdgeIndices[i]];
            var edge = result.CriticalCycle[i];
            Assert.Equal(p.From, teg.Transitions[edge.From]);
            Assert.Equal(p.To, teg.Transitions[edge.To]);
            Assert.Equal(p.HoldingTime, edge.Weight);
            Assert.Equal((double)p.InitialTokens, edge.TransitTime);
        }
        Assert.Equal(result.CycleTime, teg.CycleTimeDirect());
        Assert.True(result.CycleTime.ApproximatelyEquals(teg.CycleTime()));
    }

    /// <summary>Cross-checks competing marked circuits and transient parts in live event graphs.</summary>
    /// <remarks>Karp (1978) on the companion matrix supplies an independent reference.</remarks>
    [Fact]
    public void SeededLiveGraphsMatchCompanionCycleTime()
    {
        var random = new Random(61749);
        for (var trial = 0; trial < 80; trial++)
        {
            var n = random.Next(1, 6);
            var names = Enumerable.Range(0, n).Select(i => $"t{i}").ToArray();
            var places = new List<TegPlace>();
            var count = random.Next(1, 4 * n + 1);
            for (var i = 0; i < count; i++)
            {
                var from = random.Next(n);
                var to = random.Next(n);
                // The zero-token subgraph follows a strict topological order.
                var marking = from < to && random.Next(2) == 0 ? 0 : random.Next(1, 8);
                places.Add(new TegPlace($"p{i}", names[from], names[to], random.Next(50) / 4.0, marking));
            }
            var teg = new TimedEventGraph(names, places);
            Assert.True(teg.CycleTimeDirect().ApproximatelyEquals(teg.CycleTime()), $"Trial {trial}");
        }
    }

    /// <summary>Checks the empty maximum on an acyclic TEG and the empty digraph.</summary>
    /// <remarks>See Baccelli et al. (1992), §3.7, for the max-plus zero convention.</remarks>
    [Fact]
    public void NoCircuitGivesEpsilonAndNoWitness()
    {
        var teg = new TimedEventGraph(["a", "b", "c"],
            [new("ab", "a", "b", 8, 0), new("bc", "b", "c", 20, 5)]);
        Assert.Equal(MaxPlus.Epsilon, teg.CycleTimeDirect());
        Assert.Equal(teg.CycleTime(), teg.CycleTimeDirect());
        Assert.Empty(teg.ComputeMaximumCycleRatio().CriticalCycle);
        CheckWitness([], MaximumCycleRatio.Compute(0, []), double.NegativeInfinity);
    }

    /// <summary>Checks unbounded cycle time even in the presence of a finite competing circuit.</summary>
    /// <remarks>Uses the positive reduced circuit criterion of Lawler (1976).</remarks>
    [Fact]
    public void PositiveUnmarkedCircuitReturnsTopAndItsOwnWitness()
    {
        var teg = new TimedEventGraph(["a", "b"],
            [new("aa", "a", "a", 10, 1), new("ab", "a", "b", 0, 0),
             new("ba", "b", "a", 1e-15, 0)]);
        var result = teg.ComputeMaximumCycleRatio();
        Assert.Equal(MaxPlus.Top, teg.CycleTimeDirect());
        Assert.Equal(double.PositiveInfinity, result.Ratio);
        Assert.Equal(new[] { 1, 2 }, result.CriticalEdgeIndices.OrderBy(i => i));
        Assert.All(result.CriticalCycle, e => Assert.Equal(0.0, e.TransitTime));
    }

    /// <summary>Checks that the best ratio need not use the heaviest parallel arc.</summary>
    /// <remarks>Compares total weights divided by total transit times as in Lawler (1976).</remarks>
    [Fact]
    public void CompetingCircuitsSelectExactParallelArcAndForwardOrder()
    {
        CycleRatioEdge[] edges =
        [
            new(0, 1, 20, 10), new(0, 1, 5, 0), new(1, 2, 4, 0.5),
            new(2, 0, 2, 1), new(1, 0, 1, 1), new(2, 2, 7, 1)
        ];
        // The three-arc optimum 11 / 1.5 beats the two-arc ratio 6 and the loop 7.
        var result = MaximumCycleRatio.Compute(3, edges);
        CheckWitness(edges, result, 22.0 / 3);
        Assert.Equal(new[] { 1, 2, 3 }, result.CriticalEdgeIndices.OrderBy(i => i));
    }

    /// <summary>Checks disconnected components, a one-way bridge, a sink and an isolated vertex.</summary>
    /// <remarks>Only intra-component arcs belong to circuits (Tarjan 1972).</remarks>
    [Fact]
    public void MaximumCanLieInAnUnreachableComponent()
    {
        CycleRatioEdge[] edges =
        [
            new(0, 0, 4, 2), new(0, 1, 1e25, 0), new(1, 2, 4, 1), new(2, 1, 5, 2),
            new(2, 3, 1e25, 0), new(4, 5, 13, 3), new(5, 4, -1, 0)
        ];
        CheckWitness(edges, MaximumCycleRatio.Compute(7, edges), 4);
    }

    /// <summary>Checks that non-positive zero-transit circuits do not impose a lower bound.</summary>
    /// <remarks>See Lawler (1976) on reduced weights.</remarks>
    [Fact]
    public void NeutralAndNegativeZeroTransitCircuitsDoNotMaskNegativeOptimum()
    {
        CycleRatioEdge[] edges = [new(0, 1, 3, 0), new(1, 0, -3, 0), new(1, 1, -2, 0)];
        CheckWitness(edges, MaximumCycleRatio.Compute(2, edges), double.NegativeInfinity);
        CycleRatioEdge[] marked = [.. edges, new(1, 0, -7, 2), new(0, 0, -8, 3)];
        CheckWitness(marked, MaximumCycleRatio.Compute(2, marked), -2);
    }

    /// <summary>Checks the difference between a zero ratio and an undefined zero-over-zero circuit.</summary>
    /// <remarks>See Baccelli et al. (1992), §3.2, for the distinct max-plus unit and zero.</remarks>
    [Fact]
    public void ZeroWeightMarkedCircuitHasRatioZero()
    {
        CycleRatioEdge[] edges = [new(0, 0, 0, 0), new(0, 0, 0, 2)];
        var result = MaximumCycleRatio.Compute(1, edges);
        Assert.Equal(MaxPlus.E, result.CycleTime);
        Assert.Equal(1, Assert.Single(result.CriticalEdgeIndices));
    }

    /// <summary>Checks strict policy refinement when the gain is smaller than the tolerance.</summary>
    /// <param name="tolerance">The initial bias improvement threshold.</param>
    /// <remarks>See Cochet-Terrasson et al. (1998), IFAC SSC, on policy improvement.</remarks>
    [Theory]
    [InlineData(0.0)]
    [InlineData(MaxPlusTolerance.Default)]
    [InlineData(10.0)]
    public void CloseRatiosStillReturnTheBetterCircuit(double tolerance)
    {
        CycleRatioEdge[] edges = [new(0, 0, 2, 2), new(0, 0, 1 + 1e-13, 1)];
        var result = MaximumCycleRatio.Compute(1, edges, tolerance);
        Assert.Equal(1 + 1e-13, result.Ratio);
        Assert.Equal(1, Assert.Single(result.CriticalEdgeIndices));
    }

    /// <summary>Checks exact sums where naive floating-point addition would overflow or cancel.</summary>
    /// <remarks>Lawler's (1976) criterion depends on the sign of the whole circuit weight.</remarks>
    [Fact]
    public void ExtremeLabelsDoNotLoseTheSignOfACircuit()
    {
        var large = double.MaxValue;
        CycleRatioEdge[] finite = [new(0, 1, large, large), new(1, 0, large, large)];
        Assert.Equal(1.0, MaximumCycleRatio.Compute(2, finite).Ratio);
        CycleRatioEdge[] unbounded =
            [new(0, 1, large, 0), new(1, 2, double.Epsilon, 0), new(2, 0, -large, 0)];
        var result = MaximumCycleRatio.Compute(3, unbounded);
        Assert.Equal(double.PositiveInfinity, result.Ratio);
        Assert.Equal(new[] { 0, 1, 2 }, result.CriticalEdgeIndices.OrderBy(i => i));
        Assert.Equal(double.Epsilon, MaximumCycleRatio.Compute(1, [new(0, 0, double.Epsilon, 1)]).Ratio);
    }

    /// <summary>Checks the result and witness against all simple circuits of small multigraphs.</summary>
    /// <remarks>Uses the elementary circuit characterization of Lawler (1976).</remarks>
    [Fact]
    public void SeededSignedMultigraphsMatchExhaustiveEnumeration()
    {
        var random = new Random(71821);
        for (var trial = 0; trial < 300; trial++)
        {
            var n = random.Next(1, 7);
            var edges = new CycleRatioEdge[random.Next(0, 3 * n + 1)];
            for (var i = 0; i < edges.Length; i++)
                edges[i] = new CycleRatioEdge(random.Next(n), random.Next(n),
                    random.Next(-20, 21) / 4.0, random.Next(4) / 2.0);
            var result = MaximumCycleRatio.Compute(n, edges, trial % 2 == 0 ? 0 : MaxPlusTolerance.Default);
            CheckWitness(edges, result, Enumerate(n, edges));
        }
    }

    /// <summary>Checks graph dimensions, edge endpoints and missing collections or models.</summary>
    /// <remarks>Vertex indices follow the finite digraph convention of Lawler (1976).</remarks>
    [Fact]
    public void RejectsInvalidGraphsBeforeSolving()
    {
        Assert.Throws<ArgumentNullException>(() => MaximumCycleRatio.Compute(1, null!));
        Assert.Throws<ArgumentNullException>(() => MaximumCycleRatio.ComputeMaximumCycleRatio(null!));
        Assert.Throws<ArgumentNullException>(() => MaximumCycleRatio.CycleTimeDirect(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(-1, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(0, [new(0, 0, 1, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(2, [new(-1, 1, 1, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(2, [new(0, 2, 1, 1)]));
    }

    /// <summary>Checks label and tolerance validation across the direct entry points.</summary>
    /// <param name="value">An invalid transit time and tolerance.</param>
    /// <remarks>Weights may be signed but must be finite (Lawler 1976).</remarks>
    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    public void RejectsInvalidLabelsAndTolerances(double value)
    {
        var teg = new TimedEventGraph(["t"], []);
        Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(1, [], value));
        Assert.Throws<ArgumentOutOfRangeException>(() => teg.ComputeMaximumCycleRatio(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => teg.CycleTimeDirect(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(1, [new(0, 0, 1, value)]));
        if (double.IsNaN(value) || double.IsInfinity(value))
            Assert.Throws<ArgumentOutOfRangeException>(() => MaximumCycleRatio.Compute(1, [new(0, 0, value, 1)]));
    }

    private static double Enumerate(int n, CycleRatioEdge[] edges)
    {
        var best = double.NegativeInfinity;
        var visited = new bool[n];
        for (var start = 0; start < n; start++) Visit(start, start, 0, 0);
        return best;

        void Visit(int start, int v, double weight, double time)
        {
            visited[v] = true;
            foreach (var e in edges)
            {
                if (e.From != v || e.To < start) continue;
                var w = weight + e.Weight;
                var t = time + e.TransitTime;
                if (e.To == start)
                {
                    if (t > 0) best = Math.Max(best, w / t);
                    else if (w > 0) best = double.PositiveInfinity;
                }
                else if (!visited[e.To]) Visit(start, e.To, w, t);
            }
            visited[v] = false;
        }
    }

    private static void CheckWitness(IReadOnlyList<CycleRatioEdge> edges, MaximumCycleRatioResult result, double expected)
    {
        Assert.Equal(expected, result.Ratio);
        var cycle = result.CriticalCycle;
        Assert.Equal(cycle.Count, result.CriticalEdgeIndices.Count);
        if (double.IsNegativeInfinity(expected))
        {
            Assert.Empty(cycle);
            return;
        }

        Assert.NotEmpty(cycle);
        var vertices = new HashSet<int>();
        for (var i = 0; i < cycle.Count; i++)
        {
            Assert.True(vertices.Add(cycle[i].From));
            Assert.Equal(edges[result.CriticalEdgeIndices[i]], cycle[i]);
            Assert.Equal(cycle[i].To, cycle[(i + 1) % cycle.Count].From);
        }
        var time = cycle.Sum(e => e.TransitTime);
        var weight = cycle.Sum(e => e.Weight);
        if (double.IsPositiveInfinity(expected))
        {
            Assert.Equal(0.0, time);
            Assert.True(weight > 0);
        }
        else
        {
            Assert.True(time > 0);
            Assert.Equal(expected, weight / time);
        }
    }
}
