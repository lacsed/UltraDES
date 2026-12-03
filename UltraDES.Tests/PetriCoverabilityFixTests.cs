using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Petri net construction (weights), net sum, Fire guard, Marking ω comparisons and Karp-Miller coverability
/// (tree / graph) checked against semantic properties and brute-force reachability.
/// </summary>
[Trait("Area", "PetriFixes2")]
public class PetriCoverabilityFixTests
{
    private static string Key(PetriMarking m, Place[] places) =>
        string.Join(",", places.Select(p => m[p]?.ToString() ?? "w"));

    private static PetriMarking Mk(Place[] places, params uint[] tokens) =>
        new(places.Select((p, i) => (p, tokens[i])).ToArray());

    // ------------------------------------------------------------ (1) unweighted constructor

    [Fact]
    public void UnweightedArcConstructor_UsesWeightOne()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1"); var t = new PetriTransition("t");
        var net = new PetriNet(new (Node, Node)[] { (p0, t), (t, p1) }, "U");
        Assert.Equal(1u, net.Weight(p0, t));
        Assert.Equal(1u, net.Weight(t, p1));
        Assert.Equal(new[] { t }, net.Outputs(p0));
        Assert.Equal(new[] { t }, net.Inputs(p1));
        var m0 = Mk(new[] { p0, p1 }, 1, 0);
        Assert.Equal(new[] { t }, net.EnabledTransitions(m0));
        var m1 = net.Fire(m0, t);
        Assert.Equal(0u, m1[p0]); Assert.Equal(1u, m1[p1]);
        // same net as the weighted constructor
        var weighted = new PetriNet(new[] { new Arc(p0, t), new Arc(t, p1) }, "W");
        Assert.Equal(weighted.IncidenceMatrix(out _, out _).Cast<int>().OrderBy(x => x),
                     net.IncidenceMatrix(out _, out _).Cast<int>().OrderBy(x => x));
    }

    // ------------------------------------------------------------ (2) operator +

    [Fact]
    public void Plus_KeepsArcWeights_AndMergesSharedNodes()
    {
        var a = new Place("a"); var b = new Place("b"); var c = new Place("c");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var n1 = new PetriNet(new[] { new Arc(a, t1, 2), new Arc(t1, b, 3) }, "N1");
        var n2 = new PetriNet(new[] { new Arc(b, t2, 4), new Arc(t2, c, 1) }, "N2");
        var sum = n1 + n2;
        Assert.Equal(2u, sum.Weight(a, t1));
        Assert.Equal(3u, sum.Weight(t1, b));
        Assert.Equal(4u, sum.Weight(b, t2));
        Assert.Equal(1u, sum.Weight(t2, c));
        Assert.Equal(3, sum.Places.Count());
        Assert.Equal(2, sum.Transitions.Count());
        // operands are not modified
        Assert.Equal(0u, n1.Weight(b, t2));
        Assert.Equal(2, n1.Places.Count());
        // the sum behaves: firing t1 then t2 from (a=2, b=1)
        var m = Mk(new[] { a, b, c }, 2, 1, 0);
        var m2 = sum.Fire(m, new[] { t1, t2 });
        Assert.Equal((0u, 0u, 1u), (m2[a]!.Value, m2[b]!.Value, m2[c]!.Value));
    }

    [Fact]
    public void Plus_SameArcInBothNets_SameWeightIsKept_DifferentWeightThrows()
    {
        var a = new Place("a"); var t = new PetriTransition("t"); var b = new Place("b");
        var n1 = new PetriNet(new[] { new Arc(a, t, 2) }, "N1");
        var n2 = new PetriNet(new[] { new Arc(a, t, 2), new Arc(t, b, 1) }, "N2");
        var sum = n1 + n2;
        Assert.Equal(2u, sum.Weight(a, t));
        Assert.Equal(1u, sum.Weight(t, b));
        var n3 = new PetriNet(new[] { new Arc(a, t, 3) }, "N3");
        Assert.Throws<InvalidOperationException>(() => n1 + n3);
    }

    // ------------------------------------------------------------ (3) Fire guard

    [Fact]
    public void Fire_DisabledTransition_Throws_InsteadOfWrappingTheUnsignedCounter()
    {
        var p = new Place("p"); var q = new Place("q"); var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t, 2), new Arc(t, q, 1) }, "N");
        var m = Mk(new[] { p, q }, 1, 0);
        Assert.Empty(net.EnabledTransitions(m));
        Assert.Throws<InvalidOperationException>(() => net.Fire(m, t));
        Assert.Throws<InvalidOperationException>(() => net.Fire(m, new[] { t }));
        // the marking is immutable and unchanged
        Assert.Equal(1u, m[p]);
        // enabled firing still works, also in sequences
        var m2 = net.Fire(Mk(new[] { p, q }, 4, 0), new[] { t, t });
        Assert.Equal(0u, m2[p]); Assert.Equal(2u, m2[q]);
    }

    [Fact]
    public void Fire_OmegaPlaceStaysOmega_AndIsAlwaysEnough()
    {
        var p = new Place("p"); var q = new Place("q"); var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t, 5), new Arc(t, q, 1) }, "N");
        var m = new PetriMarking(new (Place, uint?)[] { (p, null), (q, 0u) });
        Assert.Contains(t, net.EnabledTransitions(m));
        var m1 = net.Fire(m, t);
        Assert.Null(m1[p]);
        Assert.Equal(1u, m1[q]);
    }

    // ------------------------------------------------------------ (4a) Marking ω comparisons

    [Fact]
    public void MarkingComparison_TreatsOmegaAsInfinity_IncludingOmegaVsOmega()
    {
        var p = new Place("p"); var q = new Place("q");
        PetriMarking M(uint? a, uint? b) => new(new (Place, uint?)[] { (p, a), (q, b) });
        Assert.True(M(1, null) <= M(1, null));
        Assert.True(M(1, null) >= M(1, null));
        Assert.True(M(1, 3) <= M(1, null));
        Assert.True(M(1, null) >= M(1, 3));
        Assert.False(M(1, null) <= M(1, 3));
        Assert.False(M(1, 3) >= M(1, null));
        Assert.True(M(null, null) >= M(7, 7));
        Assert.True(M(2, 2) <= M(null, null));
        Assert.False(M(2, 5) <= M(3, 4));
        Assert.True(M(2, 4) <= M(3, 4));
    }

    // ------------------------------------------------------------ (4b) coverability

    [Fact]
    public void Coverability_UnboundedGenerator_ReportsOmegaMarkingsOnTheEdges()
    {
        // t: p -> p + q. Karp-Miller: (1,0) -t-> (1,ω) -t-> (1,ω)
        var p = new Place("p"); var q = new Place("q"); var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p), new Arc(t, q) }, "Gen");
        var places = new[] { p, q };
        var m0 = Mk(places, 1, 0);
        var tree = net.CoverabilityTree(m0).Select(e => (Key(e.o, places), e.t.ToString(), Key(e.d, places))).ToArray();
        Assert.Equal(new[] { ("1,0", "t", "1,w"), ("1,w", "t", "1,w") }, tree);
        var graph = net.CoverabilityGraph(m0).Select(e => (Key(e.o, places), e.t.ToString(), Key(e.d, places)))
                       .Distinct().OrderBy(x => x).ToArray();
        Assert.Equal(new[] { ("1,0", "t", "1,w"), ("1,w", "t", "1,w") }, graph);
        Assert.Null(net.ReachabilityTree(m0));
    }

    [Fact]
    public void Coverability_TwoPlacesGrowingAfterEachOther_BothBecomeOmega()
    {
        // t1: p -> p + q ; t2: q -> q + r (r grows only once q > 0; q is ω after t1)
        var p = new Place("p"); var q = new Place("q"); var r = new Place("r");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var net = new PetriNet(new[]
        {
            new Arc(p, t1), new Arc(t1, p), new Arc(t1, q),
            new Arc(q, t2), new Arc(t2, q), new Arc(t2, r),
        }, "Two");
        var places = new[] { p, q, r };
        var graph = net.CoverabilityGraph(Mk(places, 1, 0, 0)).ToArray();
        var nodes = graph.SelectMany(e => new[] { Key(e.o, places), Key(e.d, places) }).ToHashSet();
        Assert.Contains("1,w,w", nodes);
        Assert.DoesNotContain(nodes, k => k.StartsWith("1,0,") && k != "1,0,0");
    }

    [Fact]
    public void Coverability_BoundedNet_IsTheReachabilityGraph_AndReachabilityTreeIsNotNull()
    {
        var p1 = new Place("p1"); var p2 = new Place("p2");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var net = new PetriNet(new[] { new Arc(p1, t1), new Arc(t1, p2), new Arc(p2, t2), new Arc(t2, p1) }, "Cycle");
        var places = new[] { p1, p2 };
        var m0 = Mk(places, 2, 0);
        var graph = net.CoverabilityGraph(m0).Select(e => (Key(e.o, places), e.t.ToString(), Key(e.d, places)))
                       .Distinct().OrderBy(x => x).ToArray();
        Assert.Equal(new[] { ("0,2", "t2", "1,1"), ("1,1", "t1", "0,2"), ("1,1", "t2", "2,0"), ("2,0", "t1", "1,1") }, graph);
        Assert.NotNull(net.ReachabilityTree(m0));
    }

    [Fact]
    public void MarkingEquality_IsSymmetric_ContentBased_AndHashConsistent()
    {
        var p = new Place("p"); var q = new Place("q");
        var a = new PetriMarking(new (Place, uint?)[] { (p, 1u), (q, 0u) });
        var b = new PetriMarking(new (Place, uint?)[] { (q, 0u), (p, 1u) });
        var c = new PetriMarking(new (Place, uint?)[] { (p, 1u) });         // q absent == 0 tokens (indexer semantics)
        var d = new PetriMarking(new (Place, uint?)[] { (p, 1u), (q, null) });
        Assert.Equal(a, b); Assert.Equal(b, a);
        Assert.Equal(a, c); Assert.Equal(c, a);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(a.GetHashCode(), c.GetHashCode());
        Assert.NotEqual(a, d); Assert.NotEqual(d, a);
        Assert.NotEqual(new PetriMarking(new (Place, uint?)[] { (p, 2u) }), c);
        var set = new HashSet<PetriMarking> { a };
        Assert.Contains(b, set);
        Assert.DoesNotContain(d, set);
        Assert.True(a == b && !(a == d));
    }

    // ------------------------------------------------------------ random nets against brute force

    private static (PetriNet net, Place[] places, PetriMarking m0) RandomNet(int seed)
    {
        var rng = new Random(seed);
        var places = Enumerable.Range(0, rng.Next(2, 4)).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, rng.Next(2, 4)).Select(i => new PetriTransition($"t{i}")).ToArray();
        var arcs = new List<Arc>();
        foreach (var t in transitions)
        {
            var pre = false; var post = false;
            foreach (var p in places)
            {
                if (rng.NextDouble() < 0.4) { arcs.Add(new Arc(p, t, (uint)rng.Next(1, 3))); pre = true; }
                if (rng.NextDouble() < 0.4) { arcs.Add(new Arc(t, p, (uint)rng.Next(1, 3))); post = true; }
            }
            if (!pre) arcs.Add(new Arc(places[rng.Next(places.Length)], t, 1));
            if (!post) arcs.Add(new Arc(t, places[rng.Next(places.Length)], 1));
        }
        // a place with no arc would not belong to the net: connect it
        foreach (var p in places.Where(p => !arcs.Any(a => a.N1.Equals(p) || a.N2.Equals(p))))
            arcs.Add(new Arc(p, transitions[0], 1));
        // an arc pair (p,t) and (p,t) twice cannot happen: arcs are added once per (p,t) / (t,p)
        var net = new PetriNet(arcs, $"R{seed}");
        var allPlaces = net.Places.ToArray();
        var m0 = new PetriMarking(allPlaces.Select(p => (p, (uint)rng.Next(0, 3))).ToArray());
        return (net, allPlaces, m0);
    }

    /// <summary>Reachable markings by BFS up to <paramref name="maxStates"/> markings or depth.</summary>
    private static (Dictionary<string, PetriMarking> reach, bool complete, List<(string o, string t, string d)> edges)
        Reach(PetriNet net, Place[] places, PetriMarking m0, int maxDepth, int maxStates)
    {
        var reach = new Dictionary<string, PetriMarking> { [Key(m0, places)] = m0 };
        var edges = new List<(string, string, string)>();
        var frontier = new List<PetriMarking> { m0 };
        for (var depth = 0; depth < maxDepth && frontier.Count > 0; depth++)
        {
            var next = new List<PetriMarking>();
            foreach (var m in frontier)
                foreach (var t in net.EnabledTransitions(m))
                {
                    var n = net.Fire(m, t);
                    edges.Add((Key(m, places), t.ToString(), Key(n, places)));
                    if (reach.TryAdd(Key(n, places), n)) next.Add(n);
                    if (reach.Count > maxStates) return (reach, false, edges);
                }
            frontier = next;
        }
        return (reach, frontier.Count == 0, edges);
    }

    /// <summary>true iff the first marking is covered by (≤ with ω) the second.</summary>
    private static bool Covered(PetriMarking m, PetriMarking cover, Place[] places) =>
        places.All(p => cover[p] == null || (m[p] != null && m[p] <= cover[p]));

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 80).Select(i => new object[] { 7100 + i });

    [Theory, MemberData(nameof(Seeds))]
    public async Task CoverabilityGraph_MatchesBruteForceSemantics(int seed)
    {
        var (net, places, m0) = RandomNet(seed);
        var task = Task.Run(() => net.CoverabilityGraph(m0).ToList());
        Assert.Same(task, await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(30))));   // must terminate
        var graph = await task;

        var nodes = new Dictionary<string, PetriMarking> { [Key(m0, places)] = m0 };   // m0 is a node even when it is dead
        foreach (var (o, _, d) in graph) { nodes[Key(o, places)] = o; nodes[Key(d, places)] = d; }
        var hasOmega = nodes.Values.Any(m => places.Any(p => m[p] == null));

        // (c) every edge is an enabled firing, with ω only added by acceleration
        foreach (var (o, t, d) in graph)
        {
            Assert.Contains(t, net.EnabledTransitions(o));
            var fired = net.Fire(o, t);
            foreach (var p in places)
                Assert.True(d[p] == null || d[p] == fired[p], $"edge {Key(o, places)} -{t}-> {Key(d, places)}: place {p} differs from the firing {Key(fired, places)}");
        }

        // (d) completeness: every enabled transition of every node has an outgoing edge
        foreach (var m in nodes.Values)
            foreach (var t in net.EnabledTransitions(m))
                Assert.Contains(graph, e => Key(e.o, places) == Key(m, places) && e.t == t);

        var (reach, complete, rEdges) = Reach(net, places, m0, maxDepth: 12, maxStates: 3000);

        // (b) every reachable marking is covered by some node
        foreach (var r in reach.Values)
            Assert.True(nodes.Values.Any(n => Covered(r, n, places)), $"reachable {Key(r, places)} not covered");

        // (a) a node without ω is reachable (within the explored depth, or explored set incomplete)
        foreach (var (k, m) in nodes.Where(n => places.All(p => n.Value[p] != null)))
            if (complete) Assert.True(reach.ContainsKey(k), $"finite node {k} is not reachable");

        if (complete)
        {
            // bounded net: no ω, and coverability graph == reachability graph
            Assert.False(hasOmega, "bounded net reported ω");
            Assert.Equal(reach.Keys.OrderBy(x => x), nodes.Keys.OrderBy(x => x));
            Assert.Equal(rEdges.Distinct().OrderBy(x => x),
                         graph.Select(e => (Key(e.o, places), e.t.ToString(), Key(e.d, places))).Distinct().OrderBy(x => x));
        }
        else
        {
            // a firing sequence that returns to a marking ≥ an ancestor strictly: unbounded => ω must exist
            // (checked through the independent reachability exploration: some place exceeds every finite node)
            var maxFinite = nodes.Values.SelectMany(m => places.Select(p => m[p])).Where(v => v != null).Select(v => v!.Value).DefaultIfEmpty(0u).Max();
            var exceeds = reach.Values.Any(r => places.Any(p => r[p] > maxFinite));
            if (exceeds) Assert.True(hasOmega, "reachable markings exceed every finite node but no ω was reported");
        }

        // tree and graph agree on the distinct edges; ReachabilityTree is null iff there is ω
        var tree = net.CoverabilityTree(m0).Select(e => (Key(e.o, places), e.t.ToString(), Key(e.d, places))).Distinct().OrderBy(x => x).ToArray();
        Assert.Equal(graph.Select(e => (Key(e.o, places), e.t.ToString(), Key(e.d, places))).Distinct().OrderBy(x => x), tree);
        Assert.Equal(hasOmega, net.ReachabilityTree(m0) == null);
    }
}
