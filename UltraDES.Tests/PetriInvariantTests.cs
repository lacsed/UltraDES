using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriStructural")]
public class PetriInvariantTests
{
    private static (PetriNet net, Place[] places, PetriTransition[] transitions) RandomNet(int seed, int minP = 2, int maxP = 6, int minT = 2, int maxT = 6)
    {
        var rng = new Random(seed);
        var places = Enumerable.Range(0, rng.Next(minP, maxP + 1)).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, rng.Next(minT, maxT + 1)).Select(i => new PetriTransition($"t{i}")).ToArray();
        var arcs = new List<Arc>();

        foreach (var p in places)
        {
            foreach (var t in transitions)
            {
                if (rng.NextDouble() < 0.30) arcs.Add(new Arc(p, t, (uint)rng.Next(1, 3)));
                if (rng.NextDouble() < 0.30) arcs.Add(new Arc(t, p, (uint)rng.Next(1, 3)));
            }
        }

        foreach (var p in places.Where(p => !arcs.Any(a => Equals(a.N1, p) || Equals(a.N2, p))))
            arcs.Add(new Arc(p, transitions[rng.Next(transitions.Length)], 1));
        foreach (var t in transitions.Where(t => !arcs.Any(a => Equals(a.N1, t) || Equals(a.N2, t))))
            arcs.Add(new Arc(t, places[rng.Next(places.Length)], 1));

        return (new PetriNet(arcs, $"InvRnd{seed}"), places, transitions);
    }

    private static List<PetriMarking> ExploreBoundedMarkings(PetriNet net, PetriMarking m0, int maxMarkings = 500)
    {
        var places = net.Places.ToArray();
        var visited = new HashSet<PetriMarking>();
        var queue = new Queue<PetriMarking>();
        var norm0 = new PetriMarking(places.Select(p => (p, m0[p])));
        visited.Add(norm0);
        queue.Enqueue(norm0);

        while (queue.Count > 0 && visited.Count < maxMarkings)
        {
            var cur = queue.Dequeue();
            foreach (var t in net.EnabledTransitions(cur))
            {
                var next = net.Fire(cur, t);
                if (visited.Add(next))
                {
                    queue.Enqueue(next);
                    if (visited.Count >= maxMarkings) break;
                }
            }
        }

        return visited.ToList();
    }

    [Fact]
    public void Incidence_DeterministicOrdinalOrdering_AndIndexHelpers()
    {
        var p10 = new Place("p10");
        var p2 = new Place("p2");
        var p1 = new Place("p1");
        var tb = new PetriTransition("tb");
        var ta = new PetriTransition("ta");

        var net = new PetriNet(new[]
        {
            new Arc(p2, tb, 3),
            new Arc(tb, p2, 1), // self-loop on (p2, tb): Pre=3, Post=1, C=-2
            new Arc(p10, ta, 2),
            new Arc(ta, p1, 4)
        }, "OrderTest");

        var inc = net.Incidence();

        Assert.Equal(new[] { p1, p10, p2 }, inc.Places);
        Assert.Equal(new[] { ta, tb }, inc.Transitions);

        Assert.Equal(0, inc.IndexOf(p1));
        Assert.Equal(1, inc.IndexOf(p10));
        Assert.Equal(2, inc.IndexOf(p2));
        Assert.Equal(-1, inc.IndexOf(new Place("absent")));

        Assert.Equal(0, inc.IndexOf(ta));
        Assert.Equal(1, inc.IndexOf(tb));
        Assert.Equal(-1, inc.IndexOf(new PetriTransition("absent")));

        Assert.Equal(3, inc.Pre[inc.PlaceIndices[p2], inc.TransitionIndices[tb]]);
        Assert.Equal(1, inc.Post[inc.PlaceIndices[p2], inc.TransitionIndices[tb]]);
        Assert.Equal(-2, inc[p2, tb]);
        Assert.Equal(4, inc[p1, ta]);
        Assert.Equal(-2, inc[p10, ta]);

        Assert.Throws<ArgumentNullException>(() => inc.IndexOf((Place)null!));
        Assert.Throws<ArgumentNullException>(() => inc.IndexOf((PetriTransition)null!));
        Assert.Throws<KeyNotFoundException>(() => _ = inc[new Place("absent"), ta]);
    }

    /// <summary>
    /// Producer-consumer with bounded buffer (Murata 1989; Peterson 1981).
    /// Known minimal P-invariants: {pReady, pWait}, {bufEmpty, bufFull}, {cReady, cWork}.
    /// Known minimal T-invariant: {produce, deposit, take, consume}.
    /// </summary>
    [Fact]
    public void ProducerConsumerWithBuffer_TextbookInvariantsAndStructuralProperties()
    {
        var pReady = new Place("pReady");
        var pWait = new Place("pWait");
        var bufEmpty = new Place("bufEmpty");
        var bufFull = new Place("bufFull");
        var cReady = new Place("cReady");
        var cWork = new Place("cWork");

        var produce = new PetriTransition("produce");
        var deposit = new PetriTransition("deposit");
        var take = new PetriTransition("take");
        var consume = new PetriTransition("consume");

        var net = new PetriNet(new[]
        {
            new Arc(pReady, produce), new Arc(produce, pWait),
            new Arc(pWait, deposit), new Arc(bufEmpty, deposit),
            new Arc(deposit, pReady), new Arc(deposit, bufFull),
            new Arc(cReady, take), new Arc(bufFull, take),
            new Arc(take, cWork), new Arc(take, bufEmpty),
            new Arc(cWork, consume), new Arc(consume, cReady)
        }, "ProducerConsumer");

        var pInvs = net.PlaceInvariants();
        Assert.Equal(3, pInvs.Count);

        var pStrings = pInvs.Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "bufEmpty + bufFull", "cReady + cWork", "pReady + pWait" }, pStrings);

        var tInvs = net.TransitionInvariants();
        Assert.Single(tInvs);
        Assert.Equal("consume + deposit + produce + take", tInvs[0].ToString());

        Assert.True(net.IsConservative());
        Assert.True(net.IsCoveredByPlaceInvariants());
        Assert.True(net.IsConsistent());
        Assert.True(net.IsCoveredByTransitionInvariants());
        Assert.True(net.IsStructurallyBounded());
        Assert.True(net.IsRepetitive());

        var m0 = new PetriMarking(new (Place, uint)[]
        {
            (pReady, 1), (pWait, 0), (bufEmpty, 3), (bufFull, 0), (cReady, 1), (cWork, 0)
        });
        var reachable = ExploreBoundedMarkings(net, m0);
        Assert.True(reachable.Count > 5);
        foreach (var inv in pInvs)
        {
            int expected = inv.Evaluate(m0);
            foreach (var m in reachable)
                Assert.Equal(expected, inv.Evaluate(m));
        }
    }

    /// <summary>
    /// Mutual exclusion with two processes sharing a semaphore (Murata 1989).
    /// Minimal P-invariants: {idle1, crit1}, {idle2, crit2}, {crit1, crit2, mutex}.
    /// Minimal T-invariants: {enter1, exit1}, {enter2, exit2}.
    /// </summary>
    [Fact]
    public void MutualExclusion_TextbookInvariants()
    {
        var idle1 = new Place("idle1");
        var crit1 = new Place("crit1");
        var idle2 = new Place("idle2");
        var crit2 = new Place("crit2");
        var mutex = new Place("mutex");

        var enter1 = new PetriTransition("enter1");
        var exit1 = new PetriTransition("exit1");
        var enter2 = new PetriTransition("enter2");
        var exit2 = new PetriTransition("exit2");

        var net = new PetriNet(new[]
        {
            new Arc(idle1, enter1), new Arc(mutex, enter1), new Arc(enter1, crit1),
            new Arc(crit1, exit1), new Arc(exit1, idle1), new Arc(exit1, mutex),
            new Arc(idle2, enter2), new Arc(mutex, enter2), new Arc(enter2, crit2),
            new Arc(crit2, exit2), new Arc(exit2, idle2), new Arc(exit2, mutex)
        }, "Mutex");

        var pInvs = net.PlaceInvariants();
        Assert.Equal(3, pInvs.Count);
        var pStrings = pInvs.Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "crit1 + crit2 + mutex", "crit1 + idle1", "crit2 + idle2" }, pStrings);

        var tInvs = net.TransitionInvariants();
        Assert.Equal(2, tInvs.Count);
        var tStrings = tInvs.Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "enter1 + exit1", "enter2 + exit2" }, tStrings);
    }

    /// <summary>
    /// Reversible water-formation chemical reaction 2 H2 + O2 &lt;-&gt; 2 H2O (Murata 1989, Fig. 2).
    /// Demonstrates weighted P-invariants (non-unit coefficients) and ToString formatting ("H2O + 2*O2").
    /// </summary>
    [Fact]
    public void MurataWeightedChemicalReaction_NonUnitPInvariants()
    {
        var h2 = new Place("H2");
        var o2 = new Place("O2");
        var h2o = new Place("H2O");
        var form = new PetriTransition("form");
        var split = new PetriTransition("split");

        var net = new PetriNet(new[]
        {
            new Arc(h2, form, 2), new Arc(o2, form, 1), new Arc(form, h2o, 2),
            new Arc(h2o, split, 2), new Arc(split, h2, 2), new Arc(split, o2, 1)
        }, "WaterReaction");

        var pInvs = net.PlaceInvariants();
        Assert.Equal(2, pInvs.Count);
        var pStrings = pInvs.Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "H2 + H2O", "H2O + 2*O2" }, pStrings);

        var oxygenInv = pInvs.Single(i => i.ToString() == "H2O + 2*O2");
        var m0 = new PetriMarking(new (Place, uint)[] { (h2, 4), (o2, 3), (h2o, 0) });
        Assert.Equal(6, oxygenInv.Evaluate(m0));
        Assert.Equal(6, oxygenInv.Evaluate(net.Fire(m0, form)));
        Assert.Equal(2, oxygenInv[o2]);
        Assert.Equal(0, oxygenInv[h2]);
    }

    [Fact]
    public void StructuralProperties_DistinguishBoundedConservativeRepetitiveConsistent()
    {
        // 1. Structurally bounded but NOT conservative (sink transition consumes tokens): p1 -> t1
        var p1 = new Place("p1");
        var t1 = new PetriTransition("t1");
        var sinkNet = new PetriNet(new[] { new Arc(p1, t1) }, "Sink");
        Assert.True(sinkNet.IsStructurallyBounded());
        Assert.False(sinkNet.IsConservative());
        Assert.False(sinkNet.IsCoveredByPlaceInvariants());
        Assert.False(sinkNet.IsRepetitive());
        Assert.False(sinkNet.IsConsistent());
        Assert.Empty(sinkNet.PlaceInvariants());
        Assert.Empty(sinkNet.TransitionInvariants());

        // 2. Repetitive but NOT consistent (unbounded generator): p -> t -> p, t -> q
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var genNet = new PetriNet(new[] { new Arc(p, t), new Arc(t, p), new Arc(t, q) }, "Gen");
        Assert.False(genNet.IsStructurallyBounded());
        Assert.False(genNet.IsConservative());
        Assert.True(genNet.IsRepetitive());
        Assert.False(genNet.IsConsistent());
        Assert.False(genNet.IsCoveredByTransitionInvariants());

        // 3. Empty net: vacuously true structural properties, empty invariant lists
        var emptyNet = new PetriNet(Array.Empty<Arc>(), "Empty");
        Assert.Empty(emptyNet.PlaceInvariants());
        Assert.Empty(emptyNet.TransitionInvariants());
        Assert.True(emptyNet.IsConservative());
        Assert.True(emptyNet.IsConsistent());
        Assert.True(emptyNet.IsStructurallyBounded());
        Assert.True(emptyNet.IsRepetitive());
    }

    [Fact]
    public void PlaceInvariant_EvaluateThrowsOnOmega_AndEqualityIgnoresZeroWeights()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");

        var invA = new PlaceInvariant(new Dictionary<Place, int> { [p1] = 1, [p2] = 2 });
        var invB = new PlaceInvariant(new Dictionary<Place, int> { [p1] = 1, [p2] = 2, [p3] = 0 });

        Assert.Equal(invA, invB);
        Assert.Equal(invA.GetHashCode(), invB.GetHashCode());
        Assert.Equal("p1 + 2*p2", invA.ToString());
        Assert.Equal(new[] { p1, p2 }, invB.Support);

        var omegaMarking = new PetriMarking(new (Place, uint?)[] { (p1, null), (p2, 1u) });
        Assert.Throws<ArgumentException>(() => invA.Evaluate(omegaMarking));
        Assert.Throws<ArgumentNullException>(() => invA.Evaluate(null!));

        // Omega on a place with weight 0 does not affect evaluation of the invariant's support.
        var omegaOutside = new PetriMarking(new (Place, uint?)[] { (p1, 3u), (p2, 2u), (p3, null) });
        Assert.Equal(7, invA.Evaluate(omegaOutside));

        // TransitionInvariant equality, indexer, Support, and ToString
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var tInvA = new TransitionInvariant(new Dictionary<PetriTransition, int> { [t1] = 1, [t2] = 3 });
        var tInvB = new TransitionInvariant(new Dictionary<PetriTransition, int> { [t1] = 1, [t2] = 3, [t3] = 0 });
        Assert.Equal(tInvA, tInvB);
        Assert.Equal(tInvA.GetHashCode(), tInvB.GetHashCode());
        Assert.Equal("t1 + 3*t2", tInvA.ToString());
        Assert.Equal(new[] { t1, t2 }, tInvB.Support);
        Assert.Equal(3, tInvA[t2]);
        Assert.Equal(0, tInvA[t3]);
    }

    [Fact]
    public void PlaceInvariants_LargeWeightsTriggerBigIntegerFallbackCleanly()
    {
        // Construct a cycle with large coprime weights so intermediate long products overflow
        // while the final canonical P-invariant is small (gcd cancels out).
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t0 = new PetriTransition("t0");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        const uint w = 1_000_000_007u; // prime > 10^9, w^2 > 10^18, w^3 overflows Int64
        const uint w2 = 1_000_000_009u;
        var net = new PetriNet(new[]
        {
            new Arc(p0, t0, w), new Arc(t0, p1, w2),
            new Arc(p1, t1, w2), new Arc(t1, p2, w),
            new Arc(p2, t2, w), new Arc(t2, p0, w)
        }, "BigFallback");

        // Exact P-invariant: w * M(p0) + w2 * M(p1) + w * M(p2) ?
        // Check: t0: -w*y0 + w2*y1 = 0 => y0=w2, y1=w.
        //        t1: -w2*y1 + w*y2 = 0 => y2 = w2*y1/w = w2!
        //        t2: -w*y2 + w*y0 = -w*w2 + w*w2 = 0!
        // So unique minimal P-invariant is (w2, w, w2), all < int.MaxValue!
        var pInvs = net.PlaceInvariants();
        Assert.Single(pInvs);
        Assert.Equal((int)w2, pInvs[0][p0]);
        Assert.Equal((int)w, pInvs[0][p1]);
        Assert.Equal((int)w2, pInvs[0][p2]);
    }

    [Fact]
    public void PlaceInvariants_MaxRowsExceededThrows()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var net = new PetriNet(new[] { new Arc(p1, t1), new Arc(t1, p2) }, "Tiny");

        Assert.Throws<ArgumentOutOfRangeException>(() => net.PlaceInvariants(0));
        Assert.Throws<InvalidOperationException>(() => net.PlaceInvariants(1));
    }

    public static IEnumerable<object[]> RandomSeeds() =>
        Enumerable.Range(0, 45).Select(i => new object[] { 7100 + i });

    [Theory, MemberData(nameof(RandomSeeds))]
    public void RandomNets_InvariantsSatisfyAlgebraicMinimalityCoverageAndConservation(int seed)
    {
        var (net, _, _) = RandomNet(seed);
        var inc = net.Incidence();
        var pInvs = net.PlaceInvariants();
        var tInvs = net.TransitionInvariants();

        // Check every P-invariant: y >= 0, y != 0, gcd = 1, y^T C = 0
        foreach (var inv in pInvs)
        {
            Assert.NotEmpty(inv.Support);
            Assert.All(inv.Weights.Values, w => Assert.True(w > 0));
            Assert.Equal(1, GcdAll(inv.Weights.Values));

            for (int j = 0; j < inc.Transitions.Count; j++)
            {
                long dot = 0;
                for (int i = 0; i < inc.Places.Count; i++)
                    dot += (long)inv[inc.Places[i]] * inc.C[i, j];
                Assert.Equal(0L, dot);
            }
        }

        // Pairwise minimal support for P-invariants
        for (int a = 0; a < pInvs.Count; a++)
        {
            var supA = new HashSet<Place>(pInvs[a].Support);
            for (int b = 0; b < pInvs.Count; b++)
            {
                if (a == b) continue;
                var supB = new HashSet<Place>(pInvs[b].Support);
                Assert.False(supA.IsSubsetOf(supB), $"P-invariant {pInvs[a]} has support contained in {pInvs[b]}.");
            }
        }

        // Check every T-invariant: x >= 0, x != 0, gcd = 1, C x = 0
        foreach (var inv in tInvs)
        {
            Assert.NotEmpty(inv.Support);
            Assert.All(inv.Weights.Values, w => Assert.True(w > 0));
            Assert.Equal(1, GcdAll(inv.Weights.Values));

            for (int i = 0; i < inc.Places.Count; i++)
            {
                long dot = 0;
                for (int j = 0; j < inc.Transitions.Count; j++)
                    dot += (long)inc.C[i, j] * inv[inc.Transitions[j]];
                Assert.Equal(0L, dot);
            }
        }

        // Pairwise minimal support for T-invariants
        for (int a = 0; a < tInvs.Count; a++)
        {
            var supA = new HashSet<PetriTransition>(tInvs[a].Support);
            for (int b = 0; b < tInvs.Count; b++)
            {
                if (a == b) continue;
                var supB = new HashSet<PetriTransition>(tInvs[b].Support);
                Assert.False(supA.IsSubsetOf(supB), $"T-invariant {tInvs[a]} has support contained in {tInvs[b]}.");
            }
        }

        // LP properties must agree with invariant coverage!
        var coveredPlaces = new HashSet<Place>(pInvs.SelectMany(i => i.Support));
        var coveredTransitions = new HashSet<PetriTransition>(tInvs.SelectMany(i => i.Support));

        Assert.Equal(coveredPlaces.Count == inc.Places.Count, net.IsConservative());
        Assert.Equal(net.IsConservative(), net.IsCoveredByPlaceInvariants());
        Assert.Equal(coveredTransitions.Count == inc.Transitions.Count, net.IsConsistent());
        Assert.Equal(net.IsConsistent(), net.IsCoveredByTransitionInvariants());

        if (net.IsConservative()) Assert.True(net.IsStructurallyBounded());
        if (net.IsConsistent()) Assert.True(net.IsRepetitive());

        // Conservation over BFS reachable markings from a random initial marking
        var rng = new Random(seed ^ 0x5A5A);
        var m0 = new PetriMarking(inc.Places.Select(p => (p, (uint)rng.Next(0, 3))));
        var reachable = ExploreBoundedMarkings(net, m0, maxMarkings: 200);
        foreach (var inv in pInvs)
        {
            int expected = inv.Evaluate(m0);
            foreach (var m in reachable)
                Assert.Equal(expected, inv.Evaluate(m));
        }

        // Brute-force completeness check over all 2^|P| - 1 place subsets using the independent LP oracle:
        // S is the support of a semipositive P-invariant iff the induced place-subnet on S is conservative.
        var places = inc.Places;
        var pInvSupportMasks = pInvs.Select(inv =>
        {
            int mask = 0;
            for (int i = 0; i < places.Count; i++)
                if (inv[places[i]] > 0) mask |= 1 << i;
            return mask;
        }).ToArray();

        for (int mask = 1; mask < (1 << places.Count); mask++)
        {
            var subset = new HashSet<Place>();
            for (int i = 0; i < places.Count; i++)
                if ((mask & (1 << i)) != 0) subset.Add(places[i]);

            var subArcs = net.Arcs
                .Where(a => (a.x is Place px && subset.Contains(px)) || (a.y is Place py && subset.Contains(py)))
                .Select(a => (a.x, a.y, net.Weight(a.x, a.y)))
                .ToArray();
            var subNet = new PetriNet(subArcs, "Sub");
            bool subsetHasPositivePInv = subNet.IsConservative();

            // If a subset admits a strictly positive P-invariant, it MUST contain at least one minimal support.
            if (subsetHasPositivePInv)
            {
                Assert.True(
                    pInvSupportMasks.Any(m => (m & mask) == m),
                    $"Missing minimal P-invariant: subset mask {mask} admits a positive P-invariant but contains none of the returned minimal supports.");
            }
            // Conversely, every minimal support mask itself must be conservative in its induced subnet.
            if (pInvSupportMasks.Contains(mask))
                Assert.True(subsetHasPositivePInv);
        }
    }

    private static int GcdAll(IEnumerable<int> values)
    {
        int g = 0;
        foreach (int v in values)
            g = g == 0 ? Math.Abs(v) : Gcd(g, Math.Abs(v));
        return g;
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            int t = a % b;
            a = b;
            b = t;
        }
        return a;
    }
}
