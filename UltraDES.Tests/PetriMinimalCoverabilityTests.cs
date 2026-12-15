#nullable enable
using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for <see cref="PetriNet.MinimalCoverabilityGraph(PetriMarking)"/> and
/// <see cref="PetriCoverabilityGraph"/> (Reynier and Servais, 2011/2013 monotone pruning algorithm), including
/// textbook nets, Finkel MCT pruning-flaw counterexamples, and 100 seeded random nets cross-checked against
/// existing Karp-Miller <see cref="PetriNet.CoverabilityGraph(PetriMarking)"/> and brute-force reachability.
/// </summary>
[Trait("Area", "PetriMinimalCoverability")]
public class PetriMinimalCoverabilityTests
{
    private static string Key(PetriMarking m, Place[] places) =>
        string.Join(",", places.Select(p => m[p]?.ToString() ?? "w"));

    private static PetriMarking Mk(Place[] places, params uint[] tokens) =>
        new(places.Select((p, i) => (p, tokens[i])).ToArray());

    private static PetriMarking MkOmega(Place[] places, params uint?[] tokens) =>
        new(places.Select((p, i) => (p, tokens[i])).ToArray());

    private static bool Covered(PetriMarking m, PetriMarking cover, Place[] places) =>
        places.All(p => cover[p] == null || (m[p] != null && m[p] <= cover[p]));

    private static void AssertIsAntichain(IReadOnlyList<PetriMarking> markings, Place[] places)
    {
        for (int i = 0; i < markings.Count; i++)
        {
            for (int j = 0; j < markings.Count; j++)
            {
                if (i == j) continue;
                Assert.False(
                    Covered(markings[i], markings[j], places),
                    $"MCS is not an antichain: {Key(markings[i], places)} <= {Key(markings[j], places)}.");
            }
        }
    }

    // ------------------------------------------------------------ Textbook & structural cases

    [Fact]
    public void MinimalCoverability_UnboundedGenerator_ProducesSingleOmegaNode()
    {
        // t: p -> p + q. Karp-Miller has {(1,0), (1,ω)}; MCS prunes (1,0) leaving {(1,ω)}.
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p), new Arc(t, q) }, "Gen");
        var places = new[] { p, q };
        var m0 = Mk(places, 1, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);

        Assert.False(mcg.IsBounded);
        Assert.Equal("Gen", mcg.Name);
        Assert.Same(net, mcg.Net);
        Assert.Equal(1, mcg.MarkingCount);
        Assert.Equal(1, mcg.EdgeCount);
        Assert.Equal("1,w", Key(mcg.Markings[0], places));
        Assert.Equal(mcg.Markings[0], mcg.InitialNode);
        Assert.Equal(m0, mcg.InitialMarking);
        Assert.Equal(1u, mcg.Bound(p));
        Assert.Null(mcg.Bound(q));
        Assert.Null(mcg.Bound());
        Assert.True(mcg.Covers(Mk(places, 1, 0)));
        Assert.True(mcg.Covers(Mk(places, 1, 999)));
        Assert.False(mcg.Covers(Mk(places, 2, 0)));

        var edge = Assert.Single(mcg.Edges);
        Assert.Equal(mcg.Markings[0], edge.Source);
        Assert.Equal(t, edge.Transition);
        Assert.Equal(mcg.Markings[0], edge.Target);
    }

    [Fact]
    public void MinimalCoverability_CascadingUnboundedPlaces_ProducesSingleDoubleOmegaNode()
    {
        // t1: p -> p + q ; t2: q -> q + r.
        var p = new Place("p");
        var q = new Place("q");
        var r = new Place("r");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var net = new PetriNet(new[]
        {
            new Arc(p, t1), new Arc(t1, p), new Arc(t1, q),
            new Arc(q, t2), new Arc(t2, q), new Arc(t2, r),
        }, "Cascade");
        var places = new[] { p, q, r };
        var m0 = Mk(places, 1, 0, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);

        Assert.False(mcg.IsBounded);
        Assert.Equal(1, mcg.MarkingCount);
        Assert.Equal("1,w,w", Key(mcg.Markings[0], places));
        Assert.Equal(2, mcg.EdgeCount);
        Assert.Equal(1u, mcg.Bound(p));
        Assert.Null(mcg.Bound(q));
        Assert.Null(mcg.Bound(r));
    }

    [Fact]
    public void MinimalCoverability_BoundedConservativeCycle_MatchesReachabilityGraph()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p1),
        }, "Cycle");
        var places = new[] { p1, p2 };
        var m0 = Mk(places, 2, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);

        Assert.True(mcg.IsBounded);
        Assert.Equal(2u, mcg.Bound());
        Assert.Equal(2u, mcg.Bound(p1));
        Assert.Equal(2u, mcg.Bound(p2));
        Assert.Equal(new[] { "0,2", "1,1", "2,0" }, mcg.Markings.Select(m => Key(m, places)).ToArray());
        Assert.Equal(m0, mcg.InitialNode);
        Assert.Equal(4, mcg.EdgeCount);
        AssertIsAntichain(mcg.Markings, places);
    }

    [Fact]
    public void MinimalCoverability_BoundedPureSink_PrunesStrictlyCoveredFiniteMarkings()
    {
        // p -t-> () with m0 = (3): reachable markings {(3),(2),(1),(0)}, MCS = {(3)}.
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t) }, "Sink");
        var places = new[] { p };
        var m0 = Mk(places, 3);

        var mcg = net.MinimalCoverabilityGraph(m0);

        Assert.True(mcg.IsBounded);
        Assert.Equal(3u, mcg.Bound(p));
        Assert.Equal(3u, mcg.Bound());
        Assert.Equal(1, mcg.MarkingCount);
        Assert.Equal("3", Key(mcg.Markings[0], places));
        Assert.True(mcg.Covers(Mk(places, 0)));
        Assert.True(mcg.Covers(Mk(places, 3)));
        Assert.False(mcg.Covers(Mk(places, 4)));

        var edge = Assert.Single(mcg.Edges);
        Assert.Equal(mcg.Markings[0], edge.Source);
        Assert.Equal(t, edge.Transition);
        Assert.Equal(mcg.Markings[0], edge.Target);
    }

    [Fact]
    public void MinimalCoverability_PureSource_ProducesSingleOmegaNode()
    {
        // () -t-> p with m0 = (0): MCS = {(ω)}.
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(t, p) }, "Source");
        var places = new[] { p };
        var m0 = Mk(places, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);

        Assert.False(mcg.IsBounded);
        Assert.Null(mcg.Bound(p));
        Assert.Null(mcg.Bound());
        Assert.Equal(1, mcg.MarkingCount);
        Assert.Equal("w", Key(mcg.Markings[0], places));
        Assert.Single(mcg.Edges);
    }

    [Fact]
    public void MinimalCoverability_DeadInitialMarkingAndEmptyNet()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p1, t), new Arc(p2, t), new Arc(t, p3) }, "Dead");
        var places = new[] { p1, p2, p3 };
        var m0 = Mk(places, 1, 0, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);
        Assert.True(mcg.IsBounded);
        Assert.Equal(1, mcg.MarkingCount);
        Assert.Equal(0, mcg.EdgeCount);
        Assert.Equal("1,0,0", Key(mcg.Markings[0], places));
        Assert.Empty(mcg.OutgoingEdges(mcg.Markings[0]));
        Assert.Empty(mcg.Enabled(mcg.Markings[0]));

        var empty = new PetriNet(Array.Empty<Arc>(), "Empty");
        var emptyM0 = new PetriMarking(Array.Empty<(Place, uint)>());
        var emptyMcg = empty.MinimalCoverabilityGraph(emptyM0);
        Assert.True(emptyMcg.IsBounded);
        Assert.Equal(0u, emptyMcg.Bound());
        Assert.Equal(1, emptyMcg.MarkingCount);
        Assert.Equal(0, emptyMcg.EdgeCount);
    }

    [Fact]
    public void MinimalCoverability_CompetingPruningBranches_MatchesKarpMillerClosure()
    {
        // Inspired by Geeraerts, Raskin & Van Begin (ATVA 2007) / Reynier & Servais (Petri Nets 2011):
        // two branches where one branch generates a node covering a node on another branch, while
        // a later acceleration covers the first branch's ancestor. Monotone pruning must preserve
        // the exact downward closure of Karp-Miller.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var p4 = new Place("p4");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(t1, p4),
            new Arc(p1, t2), new Arc(t2, p3),
            new Arc(p2, t3), new Arc(t3, p2), new Arc(t3, p4),
            new Arc(p3, t4), new Arc(t4, p3), new Arc(t4, p2),
        }, "CompetingBranches");

        var places = new[] { p1, p2, p3, p4 };
        var m0 = Mk(places, 1, 0, 0, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);
        AssertIsAntichain(mcg.Markings, places);
        Assert.False(mcg.IsBounded);

        // True MCS is {(0, ω, 1, ω), (1, 0, 0, 0)} (p1 = 1 is incomparable with p1 = 0).
        Assert.Equal(new[] { "0,w,1,w", "1,0,0,0" }, mcg.Markings.Select(m => Key(m, places)).ToArray());
        Assert.Equal(1u, mcg.Bound(p1));
        Assert.Null(mcg.Bound(p2));
        Assert.Equal(1u, mcg.Bound(p3));
        Assert.Null(mcg.Bound(p4));

        // Verify exact downward-closure equivalence with existing Karp-Miller CoverabilityGraph.
        var kmNodes = net.CoverabilityGraph(m0)
            .SelectMany(e => new[] { e.o, e.d })
            .Append(m0)
            .ToList();
        foreach (var km in kmNodes)
            Assert.True(mcg.Covers(km), $"KM node {Key(km, places)} not covered by MCS.");
        foreach (var mcsNode in mcg.Markings)
            Assert.True(kmNodes.Any(km => Covered(mcsNode, km, places)), $"MCS node {Key(mcsNode, places)} not covered by KM.");
    }

    [Fact]
    public void MinimalCoverability_ChainedMultiAncestorAcceleration_CoversDoubleOmega()
    {
        // anc2 = (1, 5, 0) -tA-> anc1 = (1, 1, 1) -tB-> (1, 2, 1):
        // First acceleration against anc1 turns p2 into ω -> (1, ω, 1);
        // second pass in the fixed-point loop sees anc2 = (1, 5, 0) < (1, ω, 1) and turns p3 into ω -> (1, ω, ω).
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var tA = new PetriTransition("tA");
        var tB = new PetriTransition("tB");

        var net = new PetriNet(new[]
        {
            new Arc(p1, tA), new Arc(tA, p1), new Arc(p2, tA, 4), new Arc(tA, p3, 1),
            new Arc(p1, tB), new Arc(tB, p1), new Arc(p3, tB, 1), new Arc(tB, p3, 1), new Arc(tB, p2, 1),
        }, "ChainedAccel");

        var places = new[] { p1, p2, p3 };
        var m0 = Mk(places, 1, 5, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);
        AssertIsAntichain(mcg.Markings, places);
        Assert.False(mcg.IsBounded);
        Assert.Equal(new[] { "1,w,w" }, mcg.Markings.Select(m => Key(m, places)).ToArray());
    }

    [Fact]
    public void MinimalCoverability_MutualCoveringBranches_MatchesKarpMillerClosure()
    {
        // Mutual covering across sibling branches (the pruning pattern that breaks Finkel's original MCT):
        // branch 1 produces (0,1,ω) covering branch 2's (0,0,1), while branch 2 produces (ω,0,1) covering root (1,0,0).
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p1, t2), new Arc(t2, p3),
            new Arc(p2, t3), new Arc(t3, p2), new Arc(t3, p3),
            new Arc(p3, t4), new Arc(t4, p3), new Arc(t4, p1),
        }, "MutualCovering");

        var places = new[] { p1, p2, p3 };
        var m0 = Mk(places, 1, 0, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);
        AssertIsAntichain(mcg.Markings, places);
        Assert.False(mcg.IsBounded);
        Assert.Equal(new[] { "w,w,w" }, mcg.Markings.Select(m => Key(m, places)).ToArray());

        var kmNodes = net.CoverabilityGraph(m0).SelectMany(e => new[] { e.o, e.d }).Append(m0).ToList();
        foreach (var km in kmNodes)
            Assert.True(mcg.Covers(km));
        foreach (var mcsNode in mcg.Markings)
            Assert.Contains(kmNodes, km => Covered(mcsNode, km, places));
    }

    [Fact]
    public void MinimalCoverability_ZeroWeightArc_TreatsTransitionAsUnconditionallyEnabledNoOp()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t, 0) }, "ZeroArc");
        var places = new[] { p };
        var m0 = Mk(places, 0);

        var mcg = net.MinimalCoverabilityGraph(m0);
        Assert.True(mcg.IsBounded);
        Assert.Equal(0u, mcg.Bound(p));
        Assert.Equal(1, mcg.MarkingCount);
        Assert.Single(mcg.Edges);
        Assert.Equal(new[] { t }, mcg.Enabled(mcg.Markings[0]));
    }

    [Fact]
    public void MinimalCoverability_NullAndNonMemberValidation()
    {
        var p = new Place("p");
        var other = new Place("other");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p) }, "Simple");
        var m0 = Mk(new[] { p }, 1);
        var mcg = net.MinimalCoverabilityGraph(m0);

        Assert.Throws<ArgumentNullException>(() => net.MinimalCoverabilityGraph(null!));
        Assert.Throws<ArgumentNullException>(() => mcg.Covers(null!));
        Assert.Throws<ArgumentNullException>(() => mcg.Bound(null!));
        Assert.Throws<ArgumentNullException>(() => mcg.ContainsMarking(null!));
        Assert.Throws<ArgumentNullException>(() => mcg.OutgoingEdges(null!));
        Assert.Throws<ArgumentNullException>(() => mcg.Enabled(null!));

        Assert.Equal(0u, mcg.Bound(other));
        Assert.False(mcg.ContainsMarking(Mk(new[] { p }, 5)));
        Assert.Empty(mcg.OutgoingEdges(Mk(new[] { p }, 5)));
        Assert.Empty(mcg.Enabled(Mk(new[] { p }, 5)));
        Assert.True(mcg.ContainsMarking(MkOmega(new[] { p }, 1u)));
    }

    // ------------------------------------------------------------ Random nets vs Karp-Miller & brute force

    private static (PetriNet net, Place[] places, PetriMarking m0) RandomNet(int seed)
    {
        var rng = new Random(seed);
        var places = Enumerable.Range(0, rng.Next(2, 5)).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, rng.Next(2, 5)).Select(i => new PetriTransition($"t{i}")).ToArray();
        var arcs = new List<Arc>();

        foreach (var t in transitions)
        {
            bool pre = false, post = false;
            foreach (var p in places)
            {
                if (rng.NextDouble() < 0.35) { arcs.Add(new Arc(p, t, (uint)rng.Next(1, 3))); pre = true; }
                if (rng.NextDouble() < 0.35) { arcs.Add(new Arc(t, p, (uint)rng.Next(1, 3))); post = true; }
            }
            if (!pre) arcs.Add(new Arc(places[rng.Next(places.Length)], t, 1));
            if (!post) arcs.Add(new Arc(t, places[rng.Next(places.Length)], 1));
        }

        foreach (var p in places.Where(p => !arcs.Any(a => a.N1.Equals(p) || a.N2.Equals(p))))
            arcs.Add(new Arc(p, transitions[0], 1));

        var net = new PetriNet(arcs, $"MCG_{seed}");
        var netPlaces = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray();
        var m0 = new PetriMarking(netPlaces.Select(p => (p, (uint)rng.Next(0, 3))).ToArray());
        return (net, netPlaces, m0);
    }

    private static (Dictionary<string, PetriMarking> reach, bool complete)
        BruteForceReach(PetriNet net, Place[] places, PetriMarking m0, int maxDepth, int maxStates)
    {
        var reach = new Dictionary<string, PetriMarking> { [Key(m0, places)] = m0 };
        var frontier = new List<PetriMarking> { m0 };
        for (int depth = 0; depth < maxDepth && frontier.Count > 0; depth++)
        {
            var next = new List<PetriMarking>();
            foreach (var m in frontier)
            {
                foreach (var t in net.EnabledTransitions(m))
                {
                    var n = net.Fire(m, t);
                    if (reach.TryAdd(Key(n, places), n))
                    {
                        next.Add(n);
                        if (reach.Count > maxStates)
                            return (reach, false);
                    }
                }
            }
            frontier = next;
        }
        return (reach, frontier.Count == 0);
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 100).Select(i => new object[] { 8100 + i });

    [Theory, MemberData(nameof(Seeds))]
    public async Task MinimalCoverabilityGraph_MatchesKarpMillerAndBruteForceOnRandomNets(int seed)
    {
        var (net, places, m0) = RandomNet(seed);

        var mcgTask = Task.Run(() => net.MinimalCoverabilityGraph(m0));
        Assert.Same(mcgTask, await Task.WhenAny(mcgTask, Task.Delay(TimeSpan.FromSeconds(30))));
        var mcg = await mcgTask;

        // 1. MCS must be a non-empty antichain.
        Assert.NotEmpty(mcg.Markings);
        AssertIsAntichain(mcg.Markings, places);

        // 2. InitialNode belongs to Markings and covers m0.
        Assert.Contains(mcg.InitialNode, mcg.Markings);
        Assert.True(Covered(m0, mcg.InitialNode, places));
        Assert.True(mcg.Covers(m0));

        // 3. Edge soundness & completeness.
        foreach (var (src, tr, tgt) in mcg.Edges)
        {
            Assert.True(mcg.ContainsMarking(src));
            Assert.True(mcg.ContainsMarking(tgt));
            Assert.Contains(tr, net.EnabledTransitions(src));
            var fired = net.Fire(src, tr);
            Assert.True(
                Covered(fired, tgt, places),
                $"Edge {Key(src, places)} -{tr}-> {Key(tgt, places)} does not cover successor {Key(fired, places)}.");
            // Deterministic target: first covering node in Markings.
            var firstCovering = mcg.Markings.First(m => Covered(fired, m, places));
            Assert.Equal(firstCovering, tgt);
        }

        foreach (var node in mcg.Markings)
        {
            var enabled = net.EnabledTransitions(node).OrderBy(t => t.ToString(), StringComparer.Ordinal).ToArray();
            Assert.Equal(enabled, mcg.Enabled(node));
            Assert.Equal(enabled.Length, mcg.OutgoingEdges(node).Count);
        }

        // 4. Downward closure equivalence with existing Karp-Miller CoverabilityGraph.
        var kmTask = Task.Run(() => net.CoverabilityGraph(m0).ToList());
        Assert.Same(kmTask, await Task.WhenAny(kmTask, Task.Delay(TimeSpan.FromSeconds(30))));
        var kmEdges = await kmTask;

        var kmNodes = new Dictionary<string, PetriMarking> { [Key(m0, places)] = m0 };
        foreach (var (o, _, d) in kmEdges)
        {
            kmNodes[Key(o, places)] = o;
            kmNodes[Key(d, places)] = d;
        }

        foreach (var km in kmNodes.Values)
            Assert.True(mcg.Covers(km), $"Seed {seed}: KM node {Key(km, places)} not covered by MCS.");

        foreach (var mcsNode in mcg.Markings)
        {
            Assert.True(
                kmNodes.Values.Any(km => Covered(mcsNode, km, places)),
                $"Seed {seed}: MCS node {Key(mcsNode, places)} not covered by any KM node.");
        }

        bool kmHasOmega = kmNodes.Values.Any(m => places.Any(p => m[p] == null));
        Assert.Equal(!kmHasOmega, mcg.IsBounded);

        // 5. Brute-force reachability checks.
        var (reach, complete) = BruteForceReach(net, places, m0, maxDepth: 10, maxStates: 2000);
        foreach (var r in reach.Values)
            Assert.True(mcg.Covers(r), $"Seed {seed}: reachable {Key(r, places)} not covered by MCS.");

        if (complete)
        {
            Assert.True(mcg.IsBounded);
            foreach (var mcsNode in mcg.Markings)
                Assert.True(reach.ContainsKey(Key(mcsNode, places)), $"Seed {seed}: bounded MCS node {Key(mcsNode, places)} not reachable.");

            foreach (var p in places)
            {
                uint expectedBound = reach.Values.Max(r => r[p]!.Value);
                Assert.Equal(expectedBound, mcg.Bound(p));
            }
            uint expectedOverall = places.Max(p => reach.Values.Max(r => r[p]!.Value));
            Assert.Equal(expectedOverall, mcg.Bound());
        }

        // 6. Determinism.
        var mcg2 = net.MinimalCoverabilityGraph(m0);
        Assert.Equal(mcg.Markings, mcg2.Markings);
        Assert.Equal(mcg.Edges, mcg2.Edges);
    }
}
