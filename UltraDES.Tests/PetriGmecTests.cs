using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriStructural")]
public class PetriGmecTests
{
    private static HashSet<PetriMarking> ExploreReachable(PetriNet net, PetriMarking m0, int maxMarkings = 2000)
    {
        var visited = new HashSet<PetriMarking>();
        var queue = new Queue<PetriMarking>();
        visited.Add(m0);
        queue.Enqueue(m0);

        while (queue.Count > 0 && visited.Count < maxMarkings)
        {
            var cur = queue.Dequeue();
            foreach (var t in net.EnabledTransitions(cur))
            {
                var next = net.Fire(cur, t);
                if (visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        return visited;
    }

    private static HashSet<PetriMarking> ExploreMaximallyPermissivePlant(
        PetriNet plant,
        PetriMarking m0,
        Gmec[] constraints,
        int maxMarkings = 2000)
    {
        var places = plant.Places.ToArray();
        var visited = new HashSet<PetriMarking>();
        var queue = new Queue<PetriMarking>();
        var start = new PetriMarking(places.Select(p => (p, m0[p])));
        visited.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0 && visited.Count < maxMarkings)
        {
            var cur = queue.Dequeue();
            foreach (var t in plant.EnabledTransitions(cur))
            {
                var next = plant.Fire(cur, t);
                if (constraints.All(g => g.IsSatisfiedBy(next)) && visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        return visited;
    }

    private static PetriMarking Project(PetriMarking m, Place[] plantPlaces) =>
        new PetriMarking(plantPlaces.Select(p => (p, m[p])));

    /// <summary>
    /// Textbook mutual exclusion GMEC: M(p1) + M(p2) &lt;= 1 (Yamalidou et al. 1996; Moody and Antsaklis 1998, ch. 4).
    /// Verifies monitor incidence, initial marking, admissibility under uncontrollable/unobservable transitions,
    /// and exact equality with the maximally permissive plant restriction.
    /// </summary>
    [Fact]
    public void MoodyAntsaklis_MutualExclusionMonitor_MatchesMaximallyPermissiveAndAdmissibility()
    {
        var idle1 = new Place("idle1");
        var p1 = new Place("p1");
        var idle2 = new Place("idle2");
        var p2 = new Place("p2");

        var a1 = new PetriTransition("a1");
        var b1 = new PetriTransition("b1");
        var a2 = new PetriTransition("a2");
        var b2 = new PetriTransition("b2");

        var plant = new PetriNet(new[]
        {
            new Arc(idle1, a1), new Arc(a1, p1), new Arc(p1, b1), new Arc(b1, idle1),
            new Arc(idle2, a2), new Arc(a2, p2), new Arc(p2, b2), new Arc(b2, idle2)
        }, "TwoProcesses");

        var m0 = new PetriMarking(new (Place, uint)[]
        {
            (idle1, 1), (p1, 0), (idle2, 1), (p2, 0)
        });

        var gmec = new Gmec(new Dictionary<Place, int> { [p1] = 1, [p2] = 1 }, 1);
        Assert.Equal("p1 + p2 <= 1", gmec.ToString());

        var res = plant.AddMonitors(m0, gmec);

        Assert.Single(res.MonitorPlaces);
        var monitor = res.MonitorPlaces[0];
        Assert.Equal(1u, res.ControlledInitialMarking[monitor]);

        // Monitor arcs: monitor -> a1, monitor -> a2, b1 -> monitor, b2 -> monitor
        Assert.Equal(1u, res.ControlledNet.Weight(monitor, a1));
        Assert.Equal(1u, res.ControlledNet.Weight(monitor, a2));
        Assert.Equal(1u, res.ControlledNet.Weight(b1, monitor));
        Assert.Equal(1u, res.ControlledNet.Weight(b2, monitor));
        Assert.Equal(0u, res.ControlledNet.Weight(a1, monitor));
        Assert.Equal(0u, res.ControlledNet.Weight(monitor, b1));

        // Admissibility checks (Moody and Antsaklis 1998, ch. 4)
        Assert.True(res.IsAdmissible(Array.Empty<PetriTransition>()));
        // b1 and b2 only deposit into monitor (output arcs from b1/b2 -> monitor), so uncontrollable b1/b2 is admissible!
        Assert.True(res.IsAdmissible(new[] { b1, b2 }));
        // a1 has an arc monitor -> a1 (disabling a1), so uncontrollable a1 is inadmissible!
        Assert.False(res.IsAdmissible(new[] { a1 }));
        // Unobservable b1 is connected to monitor -> inadmissible!
        Assert.False(res.IsAdmissible(Array.Empty<PetriTransition>(), unobservable: new[] { b1 }));
        // Unobservable a1 is connected to monitor -> inadmissible!
        Assert.False(res.IsAdmissible(Array.Empty<PetriTransition>(), unobservable: new[] { a1 }));

        // Controlled reachable markings must all satisfy M(p1) + M(p2) <= 1 and equal the maximally permissive set.
        var controlledReachable = ExploreReachable(res.ControlledNet, res.ControlledInitialMarking);
        var plantPlaces = plant.Places.ToArray();
        var projected = new HashSet<PetriMarking>(controlledReachable.Select(m => Project(m, plantPlaces)));
        var maxPermissive = ExploreMaximallyPermissivePlant(plant, m0, new[] { gmec });

        Assert.Equal(3, projected.Count); // (0,0), (1,0), (0,1); excludes (1,1)
        Assert.Equal(maxPermissive, projected);

        foreach (var m in controlledReachable)
        {
            Assert.True(gmec.IsSatisfiedBy(m));
            Assert.Equal(gmec.B, gmec.Evaluate(m) + (int)m[monitor]!.Value);
        }
    }

    /// <summary>
    /// Weighted and negative-coefficient GMECs enforced simultaneously:
    /// 2*M(p1) + M(p2) &lt;= 2 AND M(p2) - M(p1) &lt;= 1.
    /// </summary>
    [Fact]
    public void MultipleWeightedAndSignedGmecs_EnforceBothInvariantsExactly()
    {
        var s1 = new Place("s1");
        var p1 = new Place("p1");
        var s2 = new Place("s2");
        var p2 = new Place("p2");

        var t1In = new PetriTransition("t1In");
        var t1Out = new PetriTransition("t1Out");
        var t2In = new PetriTransition("t2In");
        var t2Out = new PetriTransition("t2Out");

        var plant = new PetriNet(new[]
        {
            new Arc(s1, t1In), new Arc(t1In, p1), new Arc(p1, t1Out), new Arc(t1Out, s1),
            new Arc(s2, t2In), new Arc(t2In, p2), new Arc(p2, t2Out), new Arc(t2Out, s2)
        }, "TwoBuffers");

        var m0 = new PetriMarking(new (Place, uint)[]
        {
            (s1, 2), (p1, 0), (s2, 3), (p2, 0)
        });

        var g1 = new Gmec(new Dictionary<Place, int> { [p1] = 2, [p2] = 1 }, 2);
        var g2 = new Gmec(new Dictionary<Place, int> { [p2] = 1, [p1] = -1 }, 1);
        Assert.Equal("-p1 + p2 <= 1", g2.ToString());

        var res = plant.AddMonitors(m0, g1, g2);
        Assert.Equal(2, res.MonitorPlaces.Count);
        Assert.Equal(2u, res.ControlledInitialMarking[res.MonitorPlaces[0]]);
        Assert.Equal(1u, res.ControlledInitialMarking[res.MonitorPlaces[1]]);

        var controlledReachable = ExploreReachable(res.ControlledNet, res.ControlledInitialMarking);
        var plantPlaces = plant.Places.ToArray();
        var projected = new HashSet<PetriMarking>(controlledReachable.Select(m => Project(m, plantPlaces)));
        var maxPermissive = ExploreMaximallyPermissivePlant(plant, m0, new[] { g1, g2 });

        Assert.Equal(maxPermissive, projected);
        foreach (var m in controlledReachable)
        {
            Assert.True(g1.IsSatisfiedBy(m));
            Assert.True(g2.IsSatisfiedBy(m));
            Assert.Equal(g1.B, g1.Evaluate(m) + (int)m[res.MonitorPlaces[0]]!.Value);
            Assert.Equal(g2.B, g2.Evaluate(m) + (int)m[res.MonitorPlaces[1]]!.Value);
        }
    }

    [Fact]
    public void RedundantConstraintAlreadyPInvariant_NoArcsAddedAndAlwaysAdmissible()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p1)
        }, "Cycle");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0) });
        var redundant = new Gmec(new Dictionary<Place, int> { [p1] = 1, [p2] = 1 }, 2);

        var res = net.AddMonitors(m0, redundant);
        Assert.Single(res.MonitorPlaces);
        Assert.Equal(1u, res.ControlledInitialMarking[res.MonitorPlaces[0]]);
        Assert.True(res.IsAdmissible(new[] { t1, t2 }, unobservable: new[] { t1, t2 }));
    }

    [Fact]
    public void ValidationAndEdgeCases_InitialViolation_Omega_NameCollision_Equality()
    {
        var monitor1Existing = new Place("monitor_1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(monitor1Existing, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, monitor1Existing)
        }, "CollisionNet");

        var m0 = new PetriMarking(new (Place, uint)[] { (monitor1Existing, 2), (p2, 1) });

        // M0 violates M(p2) <= 0
        var violated = new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 0);
        Assert.Throws<ArgumentException>(() => net.AddMonitors(m0, violated));

        // Omega on constrained place throws
        var mOmega = new PetriMarking(new (Place, uint?)[] { (monitor1Existing, 1u), (p2, null) });
        Assert.Throws<ArgumentException>(() => net.AddMonitors(mOmega, new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 5)));

        // Monitor name automatically avoids collision with existing "monitor_1"
        var valid = new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 2);
        var res = net.AddMonitors(m0, new List<Gmec> { valid });
        Assert.NotEqual(monitor1Existing, res.MonitorPlaces[0]);
        Assert.Equal("monitor_2", res.MonitorPlaces[0].ToString());

        // Gmec value equality ignores zero weights
        var gA = new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 2);
        var gB = new Gmec(new Dictionary<Place, int> { [p2] = 1, [monitor1Existing] = 0 }, 2);
        Assert.Equal(gA, gB);
        Assert.Equal(gA.GetHashCode(), gB.GetHashCode());

        // Null checks
        Assert.Throws<ArgumentNullException>(() => net.AddMonitors(null!, valid));
        Assert.Throws<ArgumentNullException>(() => net.AddMonitors(m0, (Gmec[])null!));
        Assert.Throws<ArgumentException>(() => net.AddMonitors(m0, new Gmec[] { null! }));
        Assert.Throws<ArgumentNullException>(() => res.IsAdmissible(null!));
    }

    public static IEnumerable<object[]> RandomSeeds() =>
        Enumerable.Range(0, 30).Select(i => new object[] { 5500 + i });

    /// <summary>
    /// On random pure bounded nets (conservative cycles + transitions), monitor supervision for any GMEC
    /// satisfied by M0 enforces L·M &lt;= B on every reachable marking, preserves L·M + M(monitor) = B,
    /// and matches the exact maximally permissive restriction of the plant reachability graph.
    /// </summary>
    [Theory, MemberData(nameof(RandomSeeds))]
    public void RandomPureBoundedNets_MonitorEqualsMaximallyPermissivePlantRestriction(int seed)
    {
        var rng = new Random(seed);
        int numP = rng.Next(3, 6);
        int numT = rng.Next(2, 5);
        var places = Enumerable.Range(0, numP).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, numT).Select(i => new PetriTransition($"t{i}")).ToArray();

        // Build a pure, conservative (hence bounded) net: each transition consumes from 1 place and produces in a different place.
        var arcs = new List<Arc>();
        for (int j = 0; j < numT; j++)
        {
            int src = j % numP;
            int dst = (src + rng.Next(1, numP)) % numP;
            arcs.Add(new Arc(places[src], transitions[j], 1));
            arcs.Add(new Arc(transitions[j], places[dst], 1));
        }
        // Add 1-2 extra pure transitions so every place is incident and graph has choices.
        for (int i = 0; i < numP; i++)
        {
            if (!arcs.Any(a => Equals(a.N1, places[i]) || Equals(a.N2, places[i])))
            {
                var extraT = new PetriTransition($"te{i}");
                int other = (i + 1) % numP;
                arcs.Add(new Arc(places[i], extraT, 1));
                arcs.Add(new Arc(extraT, places[other], 1));
            }
        }

        var plant = new PetriNet(arcs, $"PureRnd{seed}");
        Assert.True(plant.IsPure());

        var m0 = new PetriMarking(places.Select(p => (p, (uint)rng.Next(0, 3))));
        var weights = new Dictionary<Place, int>();
        foreach (var p in places)
        {
            int w = rng.Next(-1, 3); // {-1, 0, 1, 2}
            if (w != 0) weights[p] = w;
        }
        if (weights.Count == 0) weights[places[0]] = 1;

        var probe = new Gmec(weights, 0);
        int initVal = probe.Evaluate(m0);
        int bound = initVal + rng.Next(0, 3);
        var gmec = new Gmec(weights, bound);

        var res = plant.AddMonitors(m0, gmec);
        var monitor = res.MonitorPlaces[0];

        var controlledReachable = ExploreReachable(res.ControlledNet, res.ControlledInitialMarking, maxMarkings: 1000);
        var plantPlaces = plant.Places.ToArray();
        var projected = new HashSet<PetriMarking>(controlledReachable.Select(m => Project(m, plantPlaces)));
        var maxPermissive = ExploreMaximallyPermissivePlant(plant, m0, new[] { gmec }, maxMarkings: 1000);

        Assert.Equal(maxPermissive, projected);

        foreach (var m in controlledReachable)
        {
            Assert.True(gmec.IsSatisfiedBy(m));
            Assert.Equal(gmec.B, gmec.Evaluate(m) + (int)m[monitor]!.Value);
        }
    }
}
