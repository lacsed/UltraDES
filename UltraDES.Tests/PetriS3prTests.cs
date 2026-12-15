#nullable enable
using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for the S3PR deadlock-prevention policy of Ezpeleta, Colom and Martínez, "A Petri net based deadlock
/// prevention policy for flexible manufacturing systems", IEEE Transactions on Robotics and Automation 11(2),
/// 173-184, 1995 (doi:10.1109/70.370500). Covers the classic two-process/two-resource deadlock example, larger
/// structured examples, structural validation, and seeded random S3PRs cross-checked by brute force.
/// </summary>
[Trait("Area", "PetriStructural")]
public class PetriS3prTests
{
    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static PetriMarking M(params (Place place, uint tokens)[] entries) => new PetriMarking(entries);

    private static HashSet<PetriMarking> ExploreReachable(PetriNet net, PetriMarking m0, int maxMarkings = 100_000)
    {
        var visited = new HashSet<PetriMarking>();
        var queue = new Queue<PetriMarking>();
        visited.Add(m0);
        queue.Enqueue(m0);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var t in net.EnabledTransitions(cur))
            {
                var next = net.Fire(cur, t);
                if (visited.Add(next))
                {
                    if (visited.Count > maxMarkings)
                        throw new InvalidOperationException("State space exceeded the brute-force exploration cap.");
                    queue.Enqueue(next);
                }
            }
        }

        return visited;
    }

    private static PetriMarking Project(PetriMarking m, Place[] places) =>
        new PetriMarking(places.Select(p => (p, m[p] ?? 0u)));

    private static bool BruteForceDeadlockFree(PetriNet net, PetriMarking m0) =>
        ExploreReachable(net, m0).All(m => net.EnabledTransitions(m).Any());

    private static bool BruteForceLive(PetriNet net, PetriMarking m0)
    {
        var transitions = net.Transitions.ToArray();
        var reachable = ExploreReachable(net, m0);
        foreach (var m in reachable)
        {
            var closure = ExploreReachable(net, m);
            var enabledSomewhere = new HashSet<PetriTransition>(closure.SelectMany(c => net.EnabledTransitions(c)));
            if (!transitions.All(enabledSomewhere.Contains))
                return false;
        }
        return true;
    }

    private static string[] SortedNames(IEnumerable<Place> places) =>
        places.Select(p => p.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();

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

    private static List<string[]> BruteForceStrictMinimalSiphons(PetriNet net)
    {
        var places = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray();
        int n = places.Length;
        var siphonMasks = new List<int>();
        for (int mask = 1; mask < (1 << n); mask++)
        {
            var subset = new List<Place>();
            for (int i = 0; i < n; i++)
                if ((mask & (1 << i)) != 0) subset.Add(places[i]);
            if (net.IsSiphon(subset)) siphonMasks.Add(mask);
        }

        var minimal = siphonMasks
            .Where(m => !siphonMasks.Any(o => o != m && (o & m) == o))
            .ToList();

        var invariantMasks = net.PlaceInvariants().Select(inv =>
        {
            int mask = 0;
            for (int i = 0; i < n; i++)
                if (inv.Support.Contains(places[i])) mask |= 1 << i;
            return mask;
        }).ToList();

        var strict = minimal.Where(m => !invariantMasks.Any(im => (im & m) == im)).ToList();

        return strict.Select(m =>
        {
            var names = new List<string>();
            for (int i = 0; i < n; i++)
                if ((m & (1 << i)) != 0) names.Add(places[i].ToString());
            return names.OrderBy(s => s, StringComparer.Ordinal).ToArray();
        }).OrderBy(a => a, Comparer<string[]>.Create(CompareNameSets)).ToList();
    }

    private static List<string[]> ToNameSets(IReadOnlyList<IReadOnlyCollection<Place>> siphons) =>
        siphons.Select(SortedNames).OrderBy(a => a, Comparer<string[]>.Create(CompareNameSets)).ToList();

    private static void AssertNameSetsEqual(List<string[]> expected, List<string[]> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual[i]);
    }

    // ------------------------------------------------------------------
    // Example nets
    // ------------------------------------------------------------------

    /// <summary>
    /// The classic two-process/two-resource deadlock example used to illustrate Ezpeleta et al. (1995):
    /// process 1 uses r1 then r2, process 2 uses r2 then r1, each resource with one token. The unique strict
    /// minimal siphon is {p12, p22, r1, r2} with complementary set {p11, p21}.
    /// </summary>
    private static (PetriNet net, Place[] idle, Place[] ops, Place[] res, PetriMarking m0) BuildClassic()
    {
        var p01 = new Place("p01"); var p02 = new Place("p02");
        var p11 = new Place("p11"); var p12 = new Place("p12");
        var p21 = new Place("p21"); var p22 = new Place("p22");
        var r1 = new Place("r1"); var r2 = new Place("r2");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2"); var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4"); var t5 = new PetriTransition("t5"); var t6 = new PetriTransition("t6");

        var arcs = new[]
        {
            new Arc(p01, t1), new Arc(r1, t1), new Arc(t1, p11),
            new Arc(p11, t2), new Arc(t2, r1), new Arc(r2, t2), new Arc(t2, p12),
            new Arc(p12, t3), new Arc(t3, r2), new Arc(t3, p01),
            new Arc(p02, t4), new Arc(r2, t4), new Arc(t4, p21),
            new Arc(p21, t5), new Arc(t5, r2), new Arc(r1, t5), new Arc(t5, p22),
            new Arc(p22, t6), new Arc(t6, r1), new Arc(t6, p02),
        };
        var net = new PetriNet(arcs, "ClassicTwoProcessTwoResource");
        var m0 = M((p01, 1), (p02, 1), (r1, 1), (r2, 1));
        return (net, new[] { p01, p02 }, new[] { p11, p12, p21, p22 }, new[] { r1, r2 }, m0);
    }

    /// <summary>
    /// A dining-philosophers-style S3PR with three processes and three resources: process i holds r_i then
    /// requests r_{(i+1) mod 3}. The circular wait is a deadlock; the strict minimal siphon is
    /// {b0, b1, b2, r0, r1, r2} with complementary set {a0, a1, a2}.
    /// </summary>
    private static (PetriNet net, Place[] idle, Place[] ops, Place[] res, PetriMarking m0) BuildPhilosophers(int n)
    {
        var idle = new List<Place>(); var ops = new List<Place>(); var res = new List<Place>();
        var arcs = new List<Arc>();
        var resources = Enumerable.Range(0, n).Select(i => new Place($"r{i}")).ToArray();
        res.AddRange(resources);

        for (int i = 0; i < n; i++)
        {
            var p0 = new Place($"p0_{i}"); idle.Add(p0);
            var a = new Place($"a{i}"); var b = new Place($"b{i}"); ops.Add(a); ops.Add(b);
            var ri = resources[i]; var rnext = resources[(i + 1) % n];
            var t = new PetriTransition($"t{i}"); var u = new PetriTransition($"u{i}"); var v = new PetriTransition($"v{i}");
            arcs.Add(new Arc(p0, t)); arcs.Add(new Arc(ri, t)); arcs.Add(new Arc(t, a));
            arcs.Add(new Arc(a, u)); arcs.Add(new Arc(u, ri)); arcs.Add(new Arc(rnext, u)); arcs.Add(new Arc(u, b));
            arcs.Add(new Arc(b, v)); arcs.Add(new Arc(v, rnext)); arcs.Add(new Arc(v, p0));
        }

        var net = new PetriNet(arcs, $"Philosophers{n}");
        var entries = new List<(Place, uint)>();
        foreach (var p in idle) entries.Add((p, 1));
        foreach (var r in res) entries.Add((r, 1));
        return (net, idle.ToArray(), ops.ToArray(), res.ToArray(), M(entries.ToArray()));
    }

    /// <summary>Two processes using disjoint resources: live, no strict minimal siphon, no monitor needed.</summary>
    private static (PetriNet net, Place[] idle, Place[] ops, Place[] res, PetriMarking m0) BuildDisjoint()
    {
        var p01 = new Place("p01"); var p02 = new Place("p02");
        var p11 = new Place("p11"); var p21 = new Place("p21");
        var r1 = new Place("r1"); var r2 = new Place("r2");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3"); var t4 = new PetriTransition("t4");
        var arcs = new[]
        {
            new Arc(p01, t1), new Arc(r1, t1), new Arc(t1, p11),
            new Arc(p11, t2), new Arc(t2, r1), new Arc(t2, p01),
            new Arc(p02, t3), new Arc(r2, t3), new Arc(t3, p21),
            new Arc(p21, t4), new Arc(t4, r2), new Arc(t4, p02),
        };
        var net = new PetriNet(arcs, "DisjointResources");
        return (net, new[] { p01, p02 }, new[] { p11, p21 }, new[] { r1, r2 }, M((p01, 1), (p02, 1), (r1, 1), (r2, 1)));
    }

    /// <summary>
    /// Generates a random valid S3PR: <paramref name="numProcesses"/> simple sequential processes (random paths of
    /// 1..maxOps operation places through an idle place), each operation place assigned a resource so that every
    /// resource has at least one holder. All arc weights are 1.
    /// </summary>
    private static (PetriNet net, Place[] idle, Place[] ops, Place[] res, PetriMarking m0) RandomS3pr(
        int seed, int numProcesses, int requestedResources, int maxOps, int resourceCapacity = 1)
    {
        var rng = new Random(seed);
        var idle = new List<Place>(); var ops = new List<Place>();
        var arcs = new List<Arc>();
        var opInfos = new List<(Place op, PetriTransition entry, PetriTransition exit)>();
        var processes = new List<List<int>>();

        for (int i = 0; i < numProcesses; i++)
        {
            var p0 = new Place($"idle{i}"); idle.Add(p0);
            int len = rng.Next(1, maxOps + 1);
            var seq = new List<Place>(); var entry = new List<PetriTransition>();
            var procIndices = new List<int>();
            Place prev = p0;
            for (int j = 0; j < len; j++)
            {
                var cur = new Place($"op{i}_{j}");
                var t = new PetriTransition($"t{i}_{j}");
                arcs.Add(new Arc(prev, t)); arcs.Add(new Arc(t, cur));
                seq.Add(cur); entry.Add(t);
                prev = cur;
            }
            var tret = new PetriTransition($"t{i}_ret");
            arcs.Add(new Arc(prev, tret)); arcs.Add(new Arc(tret, p0));
            for (int j = 0; j < len; j++)
            {
                var exit = j + 1 < len ? entry[j + 1] : tret;
                procIndices.Add(opInfos.Count);
                opInfos.Add((seq[j], entry[j], exit));
            }
            processes.Add(procIndices);
            ops.AddRange(seq);
        }

        int numResources = Math.Min(requestedResources, opInfos.Count);
        var resources = Enumerable.Range(0, numResources).Select(i => new Place($"r{i}")).ToArray();
        var resOf = new Place[opInfos.Count];
        // Cover every resource with a distinct early operation place.
        for (int i = 0; i < numResources; i++) resOf[i] = resources[i];
        // Assign the rest so that consecutive operation places of a process use different resources
        // (avoids degenerate resource self-loops that would freeze a process).
        foreach (var proc in processes)
        {
            for (int j = 0; j < proc.Count; j++)
            {
                int idx = proc[j];
                if (idx < numResources) continue;
                Place? prevRes = j > 0 ? resOf[proc[j - 1]] : null;
                var candidates = resources.Where(r => prevRes is null || !r.Equals(prevRes)).ToArray();
                resOf[idx] = candidates[rng.Next(candidates.Length)];
            }
        }

        for (int i = 0; i < opInfos.Count; i++)
        {
            var (_, entry, exit) = opInfos[i];
            arcs.Add(new Arc(resOf[i], entry));
            arcs.Add(new Arc(exit, resOf[i]));
        }

        // Only resources actually used by some operation place belong to the partition.
        var usedResources = resOf.Distinct().OrderBy(r => r.ToString(), StringComparer.Ordinal).ToArray();

        var net = new PetriNet(arcs, $"S3prRnd{seed}");
        var entries = new List<(Place, uint)>();
        foreach (var p in idle) entries.Add((p, 1));
        foreach (var r in usedResources) entries.Add((r, (uint)resourceCapacity));
        var m0 = M(entries.ToArray());
        return (net, idle.ToArray(), ops.ToArray(), usedResources, m0);
    }

    /// <summary>
    /// Asserts the core correctness properties of the controlled net against brute-force exploration:
    /// deadlock-freeness, liveness, behaviour inclusion in the plant, every controlled siphon stays marked, and
    /// the monitor P-invariants hold at every reachable controlled marking.
    /// </summary>
    private static void AssertControlledCorrect(
        PetriNet net, Place[] idle, Place[] ops, Place[] res, PetriMarking m0, bool bruteForceLiveness = true)
    {
        var s3pr = new S3prNet(net, idle, ops, res, m0);
        var result = s3pr.PreventDeadlocks(verifyLiveness: true);

        Assert.True(result.IsLive);
        Assert.True(result.ControlledNet.IsDeadlockFree(result.InitialMarking));
        Assert.True(result.ControlledNet.IsLive(result.InitialMarking));
        if (bruteForceLiveness)
        {
            Assert.True(BruteForceDeadlockFree(result.ControlledNet, result.InitialMarking));
            Assert.True(BruteForceLive(result.ControlledNet, result.InitialMarking));
        }

        var plantPlaces = net.Places.ToArray();
        var plantReachable = ExploreReachable(net, m0);
        var controlledReachable = ExploreReachable(result.ControlledNet, result.InitialMarking);

        // Controlled behaviour is a subset of the plant behaviour (project onto plant places).
        foreach (var m in controlledReachable)
            Assert.Contains(Project(m, plantPlaces), plantReachable);

        for (int i = 0; i < result.ControlledSiphons.Count; i++)
        {
            var siphon = result.ControlledSiphons[i].ToArray();
            var complementary = result.ComplementarySets[i].ToArray();
            var monitor = result.MonitorPlaces[i];
            long m0S = siphon.Sum(p => (long)(m0[p] ?? 0u));

            // Plant invariant M(S) + M([S]) = M0(S) over plant reachable markings.
            foreach (var m in plantReachable)
            {
                long sum = siphon.Sum(p => (long)(m[p] ?? 0u)) + complementary.Sum(p => (long)(m[p] ?? 0u));
                Assert.Equal(m0S, sum);
            }

            foreach (var m in controlledReachable)
            {
                // Every controlled siphon stays marked.
                Assert.True(siphon.Sum(p => (long)(m[p] ?? 0u)) >= 1);
                // Monitor P-invariant M(V_S) + M([S]) = M0(S) - 1.
                long monitorSum = (long)(m[monitor] ?? 0u) + complementary.Sum(p => (long)(m[p] ?? 0u));
                Assert.Equal(m0S - 1, monitorSum);
                Assert.Equal(result.Constraints[i].B, result.Constraints[i].Evaluate(m) + (int)(m[monitor] ?? 0u));
            }
        }
    }

    // ------------------------------------------------------------------
    // Classic two-process/two-resource example (Ezpeleta et al. 1995)
    // ------------------------------------------------------------------

    [Fact]
    public void ClassicExample_ValidationAndStrictMinimalSiphon()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var s3pr = new S3prNet(net, idle, ops, res, m0);

        Assert.Equal(2, s3pr.IdlePlaces.Count);
        Assert.Equal(4, s3pr.OperationPlaces.Count);
        Assert.Equal(2, s3pr.ResourcePlaces.Count);

        Assert.Equal(new Place("r1"), s3pr.ResourceOf(new Place("p11")));
        Assert.Equal(new Place("r2"), s3pr.ResourceOf(new Place("p12")));
        Assert.Equal(new Place("r2"), s3pr.ResourceOf(new Place("p21")));
        Assert.Equal(new Place("r1"), s3pr.ResourceOf(new Place("p22")));

        Assert.Equal(new[] { "p11", "p22" }, SortedNames(s3pr.Holders(new Place("r1"))));
        Assert.Equal(new[] { "p12", "p21" }, SortedNames(s3pr.Holders(new Place("r2"))));

        var strict = s3pr.StrictMinimalSiphons();
        Assert.Single(strict);
        Assert.Equal(new[] { "p12", "p22", "r1", "r2" }, SortedNames(strict[0]));
        Assert.Equal(new[] { "p11", "p21" }, SortedNames(s3pr.ComplementarySet(strict[0])));

        // Cross-check against brute-force subset enumeration.
        AssertNameSetsEqual(BruteForceStrictMinimalSiphons(net), ToNameSets(strict));
    }

    [Fact]
    public void ClassicExample_OriginalDeadlocks_ControlledIsLive()
    {
        var (net, idle, ops, res, m0) = BuildClassic();

        // The original net deadlocks (both processes hold their first resource and wait for the other's).
        Assert.False(BruteForceDeadlockFree(net, m0));
        Assert.False(BruteForceLive(net, m0));
        Assert.False(net.IsLive(m0));
        Assert.False(net.IsDeadlockFree(m0));

        var s3pr = new S3prNet(net, idle, ops, res, m0);
        var result = s3pr.PreventDeadlocks(verifyLiveness: true);

        Assert.Single(result.MonitorPlaces);
        Assert.Single(result.ControlledSiphons);
        Assert.True(result.IsLive);
        Assert.True(BruteForceDeadlockFree(result.ControlledNet, result.InitialMarking));
        Assert.True(BruteForceLive(result.ControlledNet, result.InitialMarking));
        Assert.True(result.ControlledNet.IsLive(result.InitialMarking));
        Assert.True(result.ControlledNet.IsDeadlockFree(result.InitialMarking));
    }

    [Fact]
    public void ClassicExample_MonitorArcsAndInitialMarking()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var result = new S3prNet(net, idle, ops, res, m0).PreventDeadlocks();

        var monitor = result.MonitorPlaces[0];
        var cn = result.ControlledNet;

        // M0(V_S) = M0(S) - 1 = 2 - 1 = 1.
        Assert.Equal(1u, result.InitialMarking[monitor]);

        // Arcs from V_S to transitions that put tokens into [S]={p11,p21} (t1, t4),
        // and back from transitions that remove them (t2, t5).
        Assert.Equal(1u, cn.Weight(monitor, new PetriTransition("t1")));
        Assert.Equal(1u, cn.Weight(monitor, new PetriTransition("t4")));
        Assert.Equal(1u, cn.Weight(new PetriTransition("t2"), monitor));
        Assert.Equal(1u, cn.Weight(new PetriTransition("t5"), monitor));
        Assert.Equal(0u, cn.Weight(monitor, new PetriTransition("t2")));
        Assert.Equal(0u, cn.Weight(monitor, new PetriTransition("t5")));
        Assert.Equal(0u, cn.Weight(new PetriTransition("t1"), monitor));
        Assert.Equal(0u, cn.Weight(new PetriTransition("t4"), monitor));
        Assert.Equal(0u, cn.Weight(monitor, new PetriTransition("t3")));
        Assert.Equal(0u, cn.Weight(monitor, new PetriTransition("t6")));

        // The enforced GMEC is M(p11) + M(p21) <= 1.
        Assert.Equal("p11 + p21 <= 1", result.Constraints[0].ToString());

        // Plant places and tokens are preserved in the controlled initial marking.
        foreach (var p in net.Places)
            Assert.Equal(m0[p], result.InitialMarking[p]);
    }

    [Fact]
    public void ClassicExample_ControlledBehaviourSubsetAndSiphonMarked()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    // ------------------------------------------------------------------
    // Larger structured examples
    // ------------------------------------------------------------------

    [Fact]
    public void PhilosophersThree_ControlledIsLiveAndDeadlockFree()
    {
        var (net, idle, ops, res, m0) = BuildPhilosophers(3);
        Assert.False(BruteForceDeadlockFree(net, m0));
        Assert.False(BruteForceLive(net, m0));

        var s3pr = new S3prNet(net, idle, ops, res, m0);
        var strict = s3pr.StrictMinimalSiphons();
        Assert.Contains(strict, s => SortedNames(s).SequenceEqual(new[] { "b0", "b1", "b2", "r0", "r1", "r2" }));
        AssertNameSetsEqual(BruteForceStrictMinimalSiphons(net), ToNameSets(strict));

        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    [Fact]
    public void PhilosophersFour_ControlledIsLiveAndDeadlockFree()
    {
        var (net, idle, ops, res, m0) = BuildPhilosophers(4);
        Assert.False(BruteForceDeadlockFree(net, m0));
        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    [Fact]
    public void DisjointResources_NoStrictSiphon_NoMonitor_StillLive()
    {
        var (net, idle, ops, res, m0) = BuildDisjoint();
        var s3pr = new S3prNet(net, idle, ops, res, m0);

        Assert.Empty(s3pr.StrictMinimalSiphons());
        Assert.True(BruteForceLive(net, m0));

        var result = s3pr.PreventDeadlocks(verifyLiveness: true);
        Assert.Empty(result.MonitorPlaces);
        Assert.Empty(result.ControlledSiphons);
        Assert.True(result.IsLive);
        Assert.True(BruteForceLive(result.ControlledNet, result.InitialMarking));
    }

    // ------------------------------------------------------------------
    // Convenience entry points on PetriNet
    // ------------------------------------------------------------------

    [Fact]
    public void PetriNetConvenienceEntryPoints_MatchS3prNet()
    {
        var (net, idle, ops, res, m0) = BuildClassic();

        var viaClass = new S3prNet(net, idle, ops, res, m0).PreventDeadlocks();
        var viaAsS3pr = net.AsS3pr(idle, ops, res, m0).PreventDeadlocks();
        var viaDirect = net.PreventS3prDeadlocks(idle, ops, res, m0);

        Assert.Equal(viaClass.ControlledSiphons.Count, viaAsS3pr.ControlledSiphons.Count);
        Assert.Equal(viaClass.ControlledSiphons.Count, viaDirect.ControlledSiphons.Count);
        Assert.Equal(
            SortedNames(viaClass.ControlledSiphons[0]),
            SortedNames(viaDirect.ControlledSiphons[0]));
        Assert.True(viaDirect.ControlledNet.IsLive(viaDirect.InitialMarking));
    }

    // ------------------------------------------------------------------
    // Seeded random S3PRs cross-checked by brute force
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(11)]
    [InlineData(13)]
    [InlineData(17)]
    [InlineData(23)]
    [InlineData(42)]
    [InlineData(99)]
    public void RandomTwoProcessTwoResource_ControlledCorrect_BruteForce(int seed)
    {
        var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses: 2, requestedResources: 2, maxOps: 2);
        var s3pr = new S3prNet(net, idle, ops, res, m0);
        AssertNameSetsEqual(BruteForceStrictMinimalSiphons(net), ToNameSets(s3pr.StrictMinimalSiphons()));
        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(13)]
    [InlineData(21)]
    [InlineData(34)]
    public void RandomThreeProcessThreeResource_ControlledCorrect_BruteForce(int seed)
    {
        var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses: 3, requestedResources: 3, maxOps: 1);
        var s3pr = new S3prNet(net, idle, ops, res, m0);
        AssertNameSetsEqual(BruteForceStrictMinimalSiphons(net), ToNameSets(s3pr.StrictMinimalSiphons()));
        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(10)]
    [InlineData(14)]
    [InlineData(18)]
    [InlineData(22)]
    public void RandomTwoProcessThreeResource_ControlledCorrect_BruteForce(int seed)
    {
        var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses: 2, requestedResources: 3, maxOps: 2);
        var s3pr = new S3prNet(net, idle, ops, res, m0);
        AssertNameSetsEqual(BruteForceStrictMinimalSiphons(net), ToNameSets(s3pr.StrictMinimalSiphons()));
        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(25)]
    [InlineData(30)]
    public void RandomThreeProcessTwoResource_ControlledCorrect_BruteForce(int seed)
    {
        var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses: 3, requestedResources: 2, maxOps: 2);
        var s3pr = new S3prNet(net, idle, ops, res, m0);
        AssertNameSetsEqual(BruteForceStrictMinimalSiphons(net), ToNameSets(s3pr.StrictMinimalSiphons()));
        AssertControlledCorrect(net, idle, ops, res, m0);
    }

    [Fact]
    public void RandomS3pr_StressBattery_ControlledLiveAndDeadlockFree()
    {
        // Larger nets (up to 3 operation places per process): use the fast SCC-based library liveness checks
        // plus brute-force reachable-set invariants, across a wide seed/parameter sweep.
        for (int seed = 300; seed < 360; seed++)
        {
            int numProcesses = 2 + (seed % 2);          // 2 or 3
            int requestedResources = 2 + (seed % 2);    // 2 or 3
            int maxOps = 1 + (seed % 3);                // 1, 2 or 3
            var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses, requestedResources, maxOps);
            AssertControlledCorrect(net, idle, ops, res, m0, bruteForceLiveness: false);
        }
    }

    [Fact]
    public void RandomS3pr_WhenOriginalDeadlocks_ControlledFixesIt()
    {
        int deadlockingCount = 0;
        for (int seed = 100; seed < 140; seed++)
        {
            var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses: 2, requestedResources: 2, maxOps: 2);
            if (BruteForceDeadlockFree(net, m0)) continue;
            deadlockingCount++;
            AssertControlledCorrect(net, idle, ops, res, m0);
        }
        // Ensure the battery actually exercises deadlocking plants (the controller does real work).
        Assert.True(deadlockingCount > 0, "Expected at least one deadlocking random S3PR in the seed range.");
    }

    [Fact]
    public void RandomS3pr_MultiTokenResources_ControlledCorrect()
    {
        for (int seed = 200; seed < 215; seed++)
        {
            var (net, idle, ops, res, m0) = RandomS3pr(seed, numProcesses: 2, requestedResources: 2, maxOps: 2, resourceCapacity: 2);
            AssertControlledCorrect(net, idle, ops, res, m0);
        }
    }

    // ------------------------------------------------------------------
    // Structural validation failures
    // ------------------------------------------------------------------

    [Fact]
    public void Validation_NullArguments_Throw()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        Assert.Throws<ArgumentNullException>(() => new S3prNet(null!, idle, ops, res, m0));
        Assert.Throws<ArgumentNullException>(() => new S3prNet(net, null!, ops, res, m0));
        Assert.Throws<ArgumentNullException>(() => new S3prNet(net, idle, null!, res, m0));
        Assert.Throws<ArgumentNullException>(() => new S3prNet(net, idle, ops, null!, m0));
        Assert.Throws<ArgumentNullException>(() => new S3prNet(net, idle, ops, res, null!));
    }

    [Fact]
    public void Validation_OverlappingPartition_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var overlappingRes = res.Concat(new[] { new Place("p11") }).ToArray();
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, overlappingRes, m0));
    }

    [Fact]
    public void Validation_PartitionDoesNotCoverNet_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var missingRes = new[] { new Place("r1") }; // omit r2
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, missingRes, m0));
    }

    [Fact]
    public void Validation_EmptyPartitionSet_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        Assert.Throws<ArgumentException>(() => new S3prNet(net, Array.Empty<Place>(), ops, res, m0));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, Array.Empty<Place>(), res, m0));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, Array.Empty<Place>(), m0));
    }

    [Fact]
    public void Validation_OperationPlaceMarkedAtM0_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var bad = m0.Update(new Place("p11"), 1);
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, res, bad));
    }

    [Fact]
    public void Validation_ResourceUnmarkedAtM0_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var bad = m0.Update(new Place("r1"), 0);
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, res, bad));
    }

    [Fact]
    public void Validation_IdleUnmarkedAtM0_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var bad = m0.Update(new Place("p01"), 0);
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, res, bad));
    }

    [Fact]
    public void Validation_OmegaInM0_Throws()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var bad = m0.Update(new Place("r1"), null);
        Assert.Throws<ArgumentException>(() => new S3prNet(net, idle, ops, res, bad));
    }

    [Fact]
    public void Validation_NonOrdinaryArc_Throws()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1"); var r = new Place("r");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var arcs = new[]
        {
            new Arc(p0, t1), new Arc(r, t1), new Arc(t1, p1, 2), // weight 2 -> not ordinary
            new Arc(p1, t2), new Arc(t2, r), new Arc(t2, p0),
        };
        var net = new PetriNet(arcs, "NonOrdinary");
        var m0 = M((p0, 1), (r, 1));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { p0 }, new[] { p1 }, new[] { r }, m0));
    }

    [Fact]
    public void Validation_NotStateMachine_TwoProcessInputs_Throws()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1"); var p2 = new Place("p2"); var r = new Place("r");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2"); var t3 = new PetriTransition("t3");
        // t2 has two process inputs (p1 and p2) -> violates the state-machine condition.
        var arcs = new[]
        {
            new Arc(p0, t1), new Arc(r, t1), new Arc(t1, p1),
            new Arc(p1, t2), new Arc(p2, t2), new Arc(t2, r), new Arc(t2, p0),
            new Arc(p0, t3), new Arc(t3, p2),
        };
        var net = new PetriNet(arcs, "NotStateMachine");
        var m0 = M((p0, 1), (r, 1));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { p0 }, new[] { p1, p2 }, new[] { r }, m0));
    }

    [Fact]
    public void Validation_ProcessNotStronglyConnected_Throws()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1"); var r = new Place("r");
        var t1 = new PetriTransition("t1");
        // p0 -> p1 but no path back to p0.
        var arcs = new[] { new Arc(p0, t1), new Arc(r, t1), new Arc(t1, p1) };
        var net = new PetriNet(arcs, "NotStronglyConnected");
        var m0 = M((p0, 1), (r, 1));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { p0 }, new[] { p1 }, new[] { r }, m0));
    }

    [Fact]
    public void Validation_CircuitNotThroughIdle_Throws()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1"); var p2 = new Place("p2");
        var r1 = new Place("r1"); var r2 = new Place("r2");
        var ta = new PetriTransition("ta"); var tb = new PetriTransition("tb");
        var tc = new PetriTransition("tc"); var td = new PetriTransition("td");
        // Strongly connected through p0, but the cycle p1 -> p2 -> p1 avoids p0.
        var arcs = new[]
        {
            new Arc(p0, ta), new Arc(r1, ta), new Arc(ta, p1),
            new Arc(p1, tb), new Arc(tb, r1), new Arc(r2, tb), new Arc(tb, p2),
            new Arc(p2, tc), new Arc(tc, r2), new Arc(r1, tc), new Arc(tc, p1),
            new Arc(p2, td), new Arc(td, r2), new Arc(td, p0),
        };
        var net = new PetriNet(arcs, "CircuitNotThroughIdle");
        var m0 = M((p0, 1), (r1, 1), (r2, 1));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { p0 }, new[] { p1, p2 }, new[] { r1, r2 }, m0));
    }

    [Fact]
    public void Validation_OperationPlaceUsesTwoResources_Throws()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1");
        var r1 = new Place("r1"); var r2 = new Place("r2");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        // Entry transition t1 acquires two resources -> operation place uses two resources.
        var arcs = new[]
        {
            new Arc(p0, t1), new Arc(r1, t1), new Arc(r2, t1), new Arc(t1, p1),
            new Arc(p1, t2), new Arc(t2, r1), new Arc(t2, r2), new Arc(t2, p0),
        };
        var net = new PetriNet(arcs, "TwoResources");
        var m0 = M((p0, 1), (r1, 1), (r2, 1));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { p0 }, new[] { p1 }, new[] { r1, r2 }, m0));
    }

    [Fact]
    public void Validation_SpuriousResourceArcs_Throws()
    {
        var p0 = new Place("p0"); var p1 = new Place("p1");
        var r1 = new Place("r1"); var r2 = new Place("r2");
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        // r2 is wired into the process but is not the unique resource of any operation place;
        // the extra resource arcs make p1 acquire two resources, which is rejected.
        var arcs = new[]
        {
            new Arc(p0, t1), new Arc(r1, t1), new Arc(t1, p1),
            new Arc(p1, t2), new Arc(t2, r1), new Arc(t2, p0),
            new Arc(r2, t1), new Arc(t2, r2),
        };
        var net = new PetriNet(arcs, "SpuriousResource");
        var m0 = M((p0, 1), (r1, 1), (r2, 1));
        Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { p0 }, new[] { p1 }, new[] { r1, r2 }, m0));
    }

    [Fact]
    public void Validation_AccessorsRejectWrongPartition_Throw()
    {
        var (net, idle, ops, res, m0) = BuildClassic();
        var s3pr = new S3prNet(net, idle, ops, res, m0);
        Assert.Throws<ArgumentException>(() => s3pr.ResourceOf(new Place("r1")));
        Assert.Throws<ArgumentException>(() => s3pr.Holders(new Place("p11")));
        Assert.Throws<ArgumentNullException>(() => s3pr.ResourceOf(null!));
        Assert.Throws<ArgumentNullException>(() => s3pr.Holders(null!));
        Assert.Throws<ArgumentNullException>(() => s3pr.ComplementarySet(null!));
    }
}
