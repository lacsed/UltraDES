using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriStructural")]
public class PetriSiphonTests
{
    private static (PetriNet net, Place[] places) RandomNet(int seed, int minP = 3, int maxP = 9)
    {
        var rng = new Random(seed);
        int numP = rng.Next(minP, maxP + 1);
        int numT = rng.Next(2, numP + 2);
        var places = Enumerable.Range(0, numP).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, numT).Select(i => new PetriTransition($"t{i}")).ToArray();
        var arcs = new List<Arc>();

        foreach (var p in places)
        {
            foreach (var t in transitions)
            {
                if (rng.NextDouble() < 0.28) arcs.Add(new Arc(p, t, (uint)rng.Next(1, 3)));
                if (rng.NextDouble() < 0.28) arcs.Add(new Arc(t, p, (uint)rng.Next(1, 3)));
            }
        }

        foreach (var p in places.Where(p => !arcs.Any(a => Equals(a.N1, p) || Equals(a.N2, p))))
            arcs.Add(new Arc(p, transitions[rng.Next(transitions.Length)], 1));
        foreach (var t in transitions.Where(t => !arcs.Any(a => Equals(a.N1, t) || Equals(a.N2, t))))
            arcs.Add(new Arc(t, places[rng.Next(places.Length)], 1));

        return (new PetriNet(arcs, $"SiphRnd{seed}"), places);
    }

    private static List<string[]> BruteForceMinimal(PetriNet net, bool traps)
    {
        var places = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray();
        int n = places.Length;
        var allMasks = new List<int>();

        for (int mask = 1; mask < (1 << n); mask++)
        {
            var subset = new List<Place>();
            for (int i = 0; i < n; i++)
                if ((mask & (1 << i)) != 0) subset.Add(places[i]);

            bool ok = traps ? net.IsTrap(subset) : net.IsSiphon(subset);
            if (ok) allMasks.Add(mask);
        }

        var minimal = new List<string[]>();
        foreach (int mask in allMasks)
        {
            bool hasProperSubset = false;
            foreach (int other in allMasks)
            {
                if (other != mask && (other & mask) == other)
                {
                    hasProperSubset = true;
                    break;
                }
            }
            if (!hasProperSubset)
            {
                var names = new List<string>();
                for (int i = 0; i < n; i++)
                    if ((mask & (1 << i)) != 0) names.Add(places[i].ToString());
                minimal.Add(names.ToArray());
            }
        }

        minimal.Sort(CompareNameSets);
        return minimal;
    }

    private static bool BruteForceCommoner(PetriNet net, PetriMarking m)
    {
        var places = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray();
        int n = places.Length;
        var markedTraps = new List<int>();
        var siphons = new List<int>();

        for (int mask = 1; mask < (1 << n); mask++)
        {
            var subset = new List<Place>();
            bool hasToken = false;
            for (int i = 0; i < n; i++)
            {
                if ((mask & (1 << i)) != 0)
                {
                    subset.Add(places[i]);
                    var v = m[places[i]];
                    if (!v.HasValue || v.Value > 0u) hasToken = true;
                }
            }

            if (net.IsSiphon(subset)) siphons.Add(mask);
            if (hasToken && net.IsTrap(subset)) markedTraps.Add(mask);
        }

        foreach (int s in siphons)
        {
            if (!markedTraps.Any(q => (q & s) == q))
                return false;
        }
        return true;
    }

    private static int CompareNameSets(string[] a, string[] b)
    {
        int len = a.Length.CompareTo(b.Length);
        if (len != 0) return len;
        for (int i = 0; i < a.Length; i++)
        {
            int cmp = StringComparer.Ordinal.Compare(a[i], b[i]);
            if (cmp != 0) return cmp;
        }
        return 0;
    }

    /// <summary>
    /// Dining Philosophers (n = 3) — classic textbook deadlock siphon example.
    /// Contains 3 philosopher cycles, 3 fork cycles (all marked traps), plus 1 deadlock minimal siphon
    /// D = {fork0, fork1, fork2, eat0, eat1, eat2} containing NO non-empty trap.
    /// Firing takeLeft0, takeLeft1, takeLeft2 empties D and deadlocks the net.
    /// </summary>
    [Fact]
    public void DiningPhilosophers3_DeadlockSiphonCommonerAndEmptySiphons()
    {
        const int n = 3;
        var think = Enumerable.Range(0, n).Select(i => new Place($"think{i}")).ToArray();
        var wait = Enumerable.Range(0, n).Select(i => new Place($"wait{i}")).ToArray();
        var eat = Enumerable.Range(0, n).Select(i => new Place($"eat{i}")).ToArray();
        var fork = Enumerable.Range(0, n).Select(i => new Place($"fork{i}")).ToArray();

        var takeL = Enumerable.Range(0, n).Select(i => new PetriTransition($"takeL{i}")).ToArray();
        var takeR = Enumerable.Range(0, n).Select(i => new PetriTransition($"takeR{i}")).ToArray();
        var putDown = Enumerable.Range(0, n).Select(i => new PetriTransition($"putDown{i}")).ToArray();

        var arcs = new List<Arc>();
        for (int i = 0; i < n; i++)
        {
            int right = (i + 1) % n;
            arcs.Add(new Arc(think[i], takeL[i]));
            arcs.Add(new Arc(fork[i], takeL[i]));
            arcs.Add(new Arc(takeL[i], wait[i]));

            arcs.Add(new Arc(wait[i], takeR[i]));
            arcs.Add(new Arc(fork[right], takeR[i]));
            arcs.Add(new Arc(takeR[i], eat[i]));

            arcs.Add(new Arc(eat[i], putDown[i]));
            arcs.Add(new Arc(putDown[i], think[i]));
            arcs.Add(new Arc(putDown[i], fork[i]));
            arcs.Add(new Arc(putDown[i], fork[right]));
        }

        var net = new PetriNet(arcs, "DiningPhil3");
        var m0 = new PetriMarking(
            think.Select(p => (p, 1u))
            .Concat(fork.Select(p => (p, 1u)))
            .Concat(wait.Select(p => (p, 0u)))
            .Concat(eat.Select(p => (p, 0u))));

        var siphons = net.MinimalSiphons();
        var deadlockSiphon = new[] { "eat0", "eat1", "eat2", "fork0", "fork1", "fork2" };

        Assert.Contains(siphons, s => s.Select(p => p.ToString()).SequenceEqual(deadlockSiphon));
        Assert.Equal(7, siphons.Count); // 3 philosopher cycles + 3 fork P-invariants + 1 deadlock siphon
        Assert.Empty(net.EmptySiphons(m0));
        Assert.False(net.IsCommonerSatisfied(m0));

        // Drive into deadlock by having all 3 philosophers take their left fork.
        var mDead = net.Fire(m0, new[] { takeL[0], takeL[1], takeL[2] });
        Assert.Empty(net.EnabledTransitions(mDead));

        var emptyAtDeadlock = net.EmptySiphons(mDead);
        Assert.Single(emptyAtDeadlock);
        Assert.Equal(deadlockSiphon, emptyAtDeadlock[0].Select(p => p.ToString()).ToArray());
    }

    /// <summary>
    /// Commoner's Theorem on Free-Choice nets (Desel and Esparza, 1995, Theorem 4.21):
    /// a free-choice net is live iff every siphon contains a marked trap.
    /// </summary>
    [Fact]
    public void FreeChoiceCommoner_DistinguishesLiveAndNonLiveFreeChoiceNets()
    {
        // Live free-choice net: choice p1 -> t1/t2, both feed back to p1 through separate paths.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        var liveFc = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(p2, t3), new Arc(t3, p1),
            new Arc(p1, t2), new Arc(t2, p3), new Arc(p3, t4), new Arc(t4, p1)
        }, "LiveFC");

        Assert.True(liveFc.IsFreeChoice());
        var mLive = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0), (p3, 0) });
        Assert.True(liveFc.IsCommonerSatisfied(mLive));
        Assert.Empty(liveFc.EmptySiphons(mLive));

        // Unmarked initial marking violates Commoner and has an empty siphon {p1, p2, p3}.
        var mEmpty = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0), (p3, 0) });
        Assert.False(liveFc.IsCommonerSatisfied(mEmpty));
        Assert.Single(liveFc.EmptySiphons(mEmpty));

        // Non-live free-choice net: p1 -> t1 -> p2 -> t3 -> p1, plus choice p1 -> t2 -> p3 (sink).
        // {p1, p2} is a minimal siphon containing NO non-empty trap (t2 drains p1 into p3).
        var deadFc = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(p2, t3), new Arc(t3, p1),
            new Arc(p1, t2), new Arc(t2, p3)
        }, "NonLiveFC");

        Assert.True(deadFc.IsFreeChoice());
        Assert.False(deadFc.IsCommonerSatisfied(mLive));
    }

    [Fact]
    public void EmptyNetAndSourceTransitionNet_EdgeCases()
    {
        var emptyNet = new PetriNet(Array.Empty<Arc>(), "Empty");
        var mEmpty = new PetriMarking(Array.Empty<(Place, uint)>());
        Assert.Empty(emptyNet.MinimalSiphons());
        Assert.Empty(emptyNet.MinimalTraps());
        Assert.Empty(emptyNet.EmptySiphons(mEmpty));
        Assert.True(emptyNet.IsCommonerSatisfied(mEmpty));

        // Net with source transition tSrc -> p1 -> tSink: no non-empty siphons and no non-empty traps!
        var p1 = new Place("p1");
        var tSrc = new PetriTransition("tSrc");
        var tSink = new PetriTransition("tSink");
        var openNet = new PetriNet(new[] { new Arc(tSrc, p1), new Arc(p1, tSink) }, "Open");
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0) });
        Assert.Empty(openNet.MinimalSiphons());
        Assert.Empty(openNet.MinimalTraps());
        Assert.True(openNet.IsCommonerSatisfied(m0));

        Assert.Throws<ArgumentNullException>(() => openNet.EmptySiphons(null!));
        Assert.Throws<ArgumentNullException>(() => openNet.IsCommonerSatisfied(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => openNet.MinimalSiphons(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => openNet.MinimalTraps(0));
    }

    public static IEnumerable<object[]> RandomSeeds() =>
        Enumerable.Range(0, 40).Select(i => new object[] { 8200 + i });

    [Theory, MemberData(nameof(RandomSeeds))]
    public void RandomNets_MinimalSiphonsTrapsEmptyAndCommonerMatchBruteForce(int seed)
    {
        var (net, places) = RandomNet(seed, minP: 3, maxP: 9);

        var actualSiphons = net.MinimalSiphons()
            .Select(s => s.Select(p => p.ToString()).ToArray())
            .ToList();
        var expectedSiphons = BruteForceMinimal(net, traps: false);

        Assert.Equal(expectedSiphons.Count, actualSiphons.Count);
        for (int i = 0; i < expectedSiphons.Count; i++)
            Assert.Equal(expectedSiphons[i], actualSiphons[i]);

        var actualTraps = net.MinimalTraps()
            .Select(q => q.Select(p => p.ToString()).ToArray())
            .ToList();
        var expectedTraps = BruteForceMinimal(net, traps: true);

        Assert.Equal(expectedTraps.Count, actualTraps.Count);
        for (int i = 0; i < expectedTraps.Count; i++)
            Assert.Equal(expectedTraps[i], actualTraps[i]);

        // Test EmptySiphons and IsCommonerSatisfied on a random marking
        var rng = new Random(seed ^ 0x1357);
        var m = new PetriMarking(places.Select(p => (p, (uint)(rng.NextDouble() < 0.45 ? 1 : 0))));

        var expectedEmpty = expectedSiphons
            .Where(s => s.All(name => m[new Place(name)] == 0u))
            .ToList();
        var actualEmpty = net.EmptySiphons(m)
            .Select(s => s.Select(p => p.ToString()).ToArray())
            .ToList();

        Assert.Equal(expectedEmpty.Count, actualEmpty.Count);
        for (int i = 0; i < expectedEmpty.Count; i++)
            Assert.Equal(expectedEmpty[i], actualEmpty[i]);

        Assert.Equal(BruteForceCommoner(net, m), net.IsCommonerSatisfied(m));
    }
}
