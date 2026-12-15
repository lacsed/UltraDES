using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for the admissible GMEC transformation of J. O. Moody and P. J. Antsaklis, "Petri net supervisors for
/// DES with uncontrollable and unobservable transitions", IEEE TAC 45(3):462-476, 2000 (doi:10.1109/9.847725),
/// also exposed in Moody and Antsaklis, Supervisory Control of Discrete Event Systems Using Petri Nets, Kluwer
/// 1998 (ch. 5), and Iordache and Antsaklis, Supervisory Control of Concurrent Systems, Birkhauser 2006 (ch. 4):
/// L' = R1 + R2*L, b' = R2*(b+1) - 1 with L'*D_uc &lt;= 0, L'*D_uo = 0 and L'*M0 &lt;= b'.
/// </summary>
[Trait("Area", "PetriStructural")]
public class PetriGmecAdmissibilityTests
{
    private static HashSet<PetriMarking> ExploreReachable(PetriNet net, PetriMarking m0, int maxMarkings, out bool complete)
    {
        var visited = new HashSet<PetriMarking> { m0 };
        var queue = new Queue<PetriMarking>();
        queue.Enqueue(m0);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var t in net.EnabledTransitions(cur))
            {
                var next = net.Fire(cur, t);
                if (visited.Add(next))
                {
                    if (visited.Count >= maxMarkings)
                    {
                        complete = false;
                        return visited;
                    }
                    queue.Enqueue(next);
                }
            }
        }

        complete = true;
        return visited;
    }

    private static PetriMarking Project(PetriMarking m, Place[] places) =>
        new PetriMarking(places.Select(p => (p, m[p])));

    private static void AssertWeights(IReadOnlyDictionary<Place, int> expectedNonZero, IReadOnlyDictionary<Place, int> actual)
    {
        Assert.Equal(expectedNonZero.Count, actual.Count);
        foreach (var kvp in expectedNonZero)
            Assert.True(actual.TryGetValue(kvp.Key, out int v) && v == kvp.Value,
                $"Expected weight {kvp.Value} at {kvp.Key}.");
    }

    /// <summary>
    /// Maximally permissive closed-loop behavior under full observation: greatest fixed point of the set of
    /// constraint-satisfying markings closed under uncontrollable firings, then BFS disabling controllable
    /// firings that leave the set (Ramadge-Wonham; Moody and Antsaklis 1998, ch. 4).
    /// </summary>
    private static HashSet<PetriMarking> MaximallyPermissiveClosedLoop(
        PetriNet plant, PetriMarking m0, Gmec constraint, HashSet<PetriTransition> uncontrollable)
    {
        var reach = ExploreReachable(plant, m0, 5000, out bool complete);
        Assert.True(complete);

        var safe = new HashSet<PetriMarking>(reach.Where(constraint.IsSatisfiedBy));
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var m in safe.ToArray())
            {
                foreach (var t in plant.EnabledTransitions(m))
                {
                    if (uncontrollable.Contains(t) && !safe.Contains(plant.Fire(m, t)))
                    {
                        safe.Remove(m);
                        changed = true;
                        break;
                    }
                }
            }
        }

        Assert.Contains(m0, safe);
        var visited = new HashSet<PetriMarking> { m0 };
        var queue = new Queue<PetriMarking>();
        queue.Enqueue(m0);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var t in plant.EnabledTransitions(cur))
            {
                var next = plant.Fire(cur, t);
                if (!safe.Contains(next)) continue;
                if (visited.Add(next)) queue.Enqueue(next);
            }
        }
        return visited;
    }

    private static IEnumerable<PetriMarking> BoxMarkings(Place[] places, uint maxTokens)
    {
        var counts = new uint[places.Length];
        while (true)
        {
            yield return new PetriMarking(places.Select((p, i) => (p, counts[i])));
            int i = 0;
            while (i < places.Length && counts[i] == maxTokens)
            {
                counts[i] = 0;
                i++;
            }
            if (i == places.Length) yield break;
            counts[i]++;
        }
    }

    /// <summary>
    /// Brute-force cross-check of a conclusive infeasibility verdict: no transformation with R1 entries in
    /// [0, maxWeight] and R2 in [1, maxR2] may satisfy all three admissibility conditions.
    /// </summary>
    private static void AssertNoSmallTransformation(
        PetriNet net, PetriMarking m0, Gmec g,
        HashSet<PetriTransition> uncontrollable, HashSet<PetriTransition> unobservable,
        int maxWeight, int maxR2)
    {
        var inc = net.Incidence();
        var places = inc.Places;
        int n = places.Count;
        var lWeights = places.Select(p => g.L.TryGetValue(p, out int w) ? w : 0).ToArray();
        var extraPlaces = g.L.Keys.Where(p => inc.IndexOf(p) < 0).ToArray();
        var r1 = new int[n];

        for (int r2 = 1; r2 <= maxR2; r2++)
        {
            while (true)
            {
                long bPrime = (long)r2 * ((long)g.B + 1) - 1;

                long lpm0 = 0;
                for (int i = 0; i < n; i++)
                    lpm0 += (r1[i] + (long)r2 * lWeights[i]) * m0[places[i]]!.Value;
                foreach (var p in extraPlaces)
                    lpm0 += (long)r2 * g.L[p] * m0[p]!.Value;

                bool ok = lpm0 <= bPrime;
                for (int j = 0; j < inc.Transitions.Count && ok; j++)
                {
                    var t = inc.Transitions[j];
                    bool isUc = uncontrollable.Contains(t);
                    bool isUo = unobservable.Contains(t);
                    if (!isUc && !isUo) continue;

                    long ld = 0;
                    for (int i = 0; i < n; i++)
                        ld += (r1[i] + (long)r2 * lWeights[i]) * inc.C[i, j];
                    if (isUo ? ld != 0 : ld > 0) ok = false;
                }

                Assert.False(ok,
                    $"Brute force found an admissible transformation (R1=[{string.Join(",", r1)}], R2={r2}) " +
                    "that the ILP declared infeasible.");

                int k = 0;
                while (k < n && r1[k] == maxWeight)
                {
                    r1[k] = 0;
                    k++;
                }
                if (k == n) break;
                r1[k]++;
            }
        }
    }

    private static (PetriNet Net, Place P1, Place P2, Place P3, Place P4,
        PetriTransition T1, PetriTransition T2, PetriTransition T3, PetriTransition T4) BuildRing4()
    {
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
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p3),
            new Arc(p3, t3), new Arc(t3, p4),
            new Arc(p4, t4), new Arc(t4, p1)
        }, "Ring4");
        return (net, p1, p2, p3, p4, t1, t2, t3, t4);
    }

    /// <summary>
    /// An already admissible constraint (mutual exclusion M(p1) + M(p2) &lt;= 1 with uncontrollable release
    /// transitions, in the style of Yamalidou et al. 1996 / Moody and Antsaklis 1998) is returned unchanged
    /// with R1 = 0 and R2 = 1.
    /// </summary>
    [Fact]
    public void AlreadyAdmissible_MutualExclusion_ReturnedUnchanged()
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

        var m0 = new PetriMarking(new (Place, uint)[] { (idle1, 1), (p1, 0), (idle2, 1), (p2, 0) });
        var gmec = new Gmec(new Dictionary<Place, int> { [p1] = 1, [p2] = 1 }, 1);
        var uc = new[] { b1, b2 };

        var res = plant.MakeAdmissible(m0, gmec, uc);

        Assert.True(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Same(gmec, res.OriginalConstraint);
        Assert.Equal(gmec, res.AdmissibleConstraint);
        Assert.Equal(1, res.R2);
        Assert.Empty(res.R1);

        var sup = res.Supervise();
        Assert.True(sup.IsAdmissible(uc));
        Assert.Equal(gmec, sup.Constraints[0]);
    }

    /// <summary>
    /// Token ring p1 -t1-&gt; p2 -t2-&gt; p3 -t3-&gt; p4 -t4-&gt; p1 with two tokens, t2 and t3 uncontrollable,
    /// constraint M(p4) &lt;= 1. The direct monitor would inhibit the uncontrollable t3, so the transformation
    /// propagates the constraint upstream: L' = (0,1,1,1), b' = 1, i.e. M(p2) + M(p3) + M(p4) &lt;= 1
    /// (the constraint-transformation pattern of Moody and Antsaklis 2000, §IV). For this net the transformed
    /// constraint happens to coincide with the maximally permissive supervisor.
    /// </summary>
    [Fact]
    public void UncontrollableChain_ConstraintMovesUpstream_MatchesMaximallyPermissive()
    {
        var (plant, p1, p2, p3, p4, t1, t2, t3, t4) = BuildRing4();
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 2), (p2, 0), (p3, 0), (p4, 0) });
        var uc = new[] { t2, t3 };
        var gmec = new Gmec(new Dictionary<Place, int> { [p4] = 1 }, 1);

        Assert.False(plant.AddMonitors(m0, gmec).IsAdmissible(uc));

        var res = plant.MakeAdmissible(m0, gmec, uc);

        Assert.True(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Same(gmec, res.OriginalConstraint);
        Assert.Equal(1, res.R2);
        AssertWeights(new Dictionary<Place, int> { [p2] = 1, [p3] = 1 }, res.R1);
        Assert.Equal(new Gmec(new Dictionary<Place, int> { [p2] = 1, [p3] = 1, [p4] = 1 }, 1), res.AdmissibleConstraint);

        // The explicit maxNodes overload agrees.
        var res2 = plant.MakeAdmissible(m0, gmec, uc, null, 1000);
        Assert.True(res2.IsFound);
        Assert.Equal(res.AdmissibleConstraint, res2.AdmissibleConstraint);

        var sup = res.Supervise();
        Assert.True(sup.IsAdmissible(uc));
        var monitor = sup.MonitorPlaces[0];
        Assert.Equal(1u, sup.ControlledInitialMarking[monitor]);
        Assert.Equal(1u, sup.ControlledNet.Weight(monitor, t1));
        Assert.Equal(0u, sup.ControlledNet.Weight(monitor, t2));
        Assert.Equal(0u, sup.ControlledNet.Weight(monitor, t3));
        Assert.Equal(0u, sup.ControlledNet.Weight(t2, monitor));
        Assert.Equal(0u, sup.ControlledNet.Weight(t3, monitor));
        Assert.Equal(1u, sup.ControlledNet.Weight(t4, monitor));

        var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 2000, out bool complete);
        Assert.True(complete);
        var plantPlaces = plant.Places.ToArray();
        var projected = new HashSet<PetriMarking>(controlled.Select(m => Project(m, plantPlaces)));

        foreach (var m in controlled)
        {
            Assert.True(gmec.IsSatisfiedBy(m));
            Assert.True(res.AdmissibleConstraint!.IsSatisfiedBy(m));
            var proj = Project(m, plantPlaces);
            foreach (var t in uc)
                if (plant.IsEnabled(proj, t))
                    Assert.True(sup.ControlledNet.IsEnabled(m, t));
        }

        var maxPermissive = MaximallyPermissiveClosedLoop(plant, m0, gmec, new HashSet<PetriTransition>(uc));
        Assert.Equal(4, projected.Count);
        Assert.Equal(maxPermissive, projected);
    }

    /// <summary>
    /// Token ring p1 -t1-&gt; p2 -t2-&gt; p3 -t3-&gt; p1 with two tokens, t2 unobservable, constraint
    /// M(p3) &lt;= 1. The transformation must make the monitor blind to t2 (L'*C_t2 = 0), yielding
    /// M(p2) + M(p3) &lt;= 1. This supervisor is strictly more restrictive than the set of constraint-satisfying
    /// plant markings, illustrating that the transformation is not maximally permissive in general
    /// (Moody and Antsaklis 2000).
    /// </summary>
    [Fact]
    public void UnobservableTransition_MonitorBecomesBlind_StrictlyMoreRestrictive()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var plant = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p3),
            new Arc(p3, t3), new Arc(t3, p1)
        }, "Ring3");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 2), (p2, 0), (p3, 0) });
        var gmec = new Gmec(new Dictionary<Place, int> { [p3] = 1 }, 1);
        var uo = new[] { t2 };
        var noUc = Array.Empty<PetriTransition>();

        Assert.False(plant.AddMonitors(m0, gmec).IsAdmissible(noUc, uo));

        var res = plant.MakeAdmissible(m0, gmec, noUc, uo);

        Assert.True(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Equal(1, res.R2);
        AssertWeights(new Dictionary<Place, int> { [p2] = 1 }, res.R1);
        Assert.Equal(new Gmec(new Dictionary<Place, int> { [p2] = 1, [p3] = 1 }, 1), res.AdmissibleConstraint);

        var sup = res.Supervise();
        Assert.True(sup.IsAdmissible(noUc, uo));
        var monitor = sup.MonitorPlaces[0];
        Assert.Equal(0u, sup.ControlledNet.Weight(monitor, t2));
        Assert.Equal(0u, sup.ControlledNet.Weight(t2, monitor));

        var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 2000, out bool ctrlComplete);
        Assert.True(ctrlComplete);
        var plantPlaces = plant.Places.ToArray();
        var projected = new HashSet<PetriMarking>(controlled.Select(m => Project(m, plantPlaces)));
        foreach (var m in controlled)
            Assert.True(gmec.IsSatisfiedBy(m));

        var plantReach = ExploreReachable(plant, m0, 2000, out bool plantComplete);
        Assert.True(plantComplete);
        var legal = new HashSet<PetriMarking>(plantReach.Where(gmec.IsSatisfiedBy));

        Assert.Equal(5, legal.Count);
        Assert.Equal(3, projected.Count);
        Assert.True(projected.IsSubsetOf(legal));
        Assert.True(projected.Count < legal.Count);
    }

    /// <summary>
    /// Ring of four places with two tokens, t2 unobservable and t3 uncontrollable, constraint M(p4) &lt;= 1:
    /// the transformation must satisfy L'*C_t2 = 0 and L'*C_t3 &lt;= 0 simultaneously, giving
    /// M(p2) + M(p3) + M(p4) &lt;= 1 with R1 = (0,1,1,0), R2 = 1.
    /// </summary>
    [Fact]
    public void UncontrollableAndUnobservable_CombinedConditions()
    {
        var (plant, p1, p2, p3, p4, t1, t2, t3, t4) = BuildRing4();
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 2), (p2, 0), (p3, 0), (p4, 0) });
        var uc = new[] { t3 };
        var uo = new[] { t2 };
        var gmec = new Gmec(new Dictionary<Place, int> { [p4] = 1 }, 1);

        Assert.False(plant.AddMonitors(m0, gmec).IsAdmissible(uc, uo));

        var res = plant.MakeAdmissible(m0, gmec, uc, uo);

        Assert.True(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Equal(1, res.R2);
        AssertWeights(new Dictionary<Place, int> { [p2] = 1, [p3] = 1 }, res.R1);
        Assert.Equal(new Gmec(new Dictionary<Place, int> { [p2] = 1, [p3] = 1, [p4] = 1 }, 1), res.AdmissibleConstraint);

        var sup = res.Supervise();
        Assert.True(sup.IsAdmissible(uc, uo));
        var monitor = sup.MonitorPlaces[0];
        Assert.Equal(0u, sup.ControlledNet.Weight(monitor, t2));
        Assert.Equal(0u, sup.ControlledNet.Weight(t2, monitor));
        Assert.Equal(0u, sup.ControlledNet.Weight(monitor, t3));
        Assert.Equal(0u, sup.ControlledNet.Weight(t3, monitor));

        var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 2000, out bool complete);
        Assert.True(complete);
        var plantPlaces = plant.Places.ToArray();
        foreach (var m in controlled)
        {
            Assert.True(gmec.IsSatisfiedBy(m));
            var proj = Project(m, plantPlaces);
            foreach (var t in uc)
                if (plant.IsEnabled(proj, t))
                    Assert.True(sup.ControlledNet.IsEnabled(m, t));
        }
    }

    /// <summary>
    /// Weighted uncontrollable arc: t1 consumes one token from p1 and deposits two in p2 (uncontrollable),
    /// t2 returns two tokens from p2 to p1. Constraint M(p2) &lt;= 2 with M0 = (1,0) transforms to
    /// 2*M(p1) + M(p2) &lt;= 2 (R1 = (2,0), R2 = 1).
    /// </summary>
    [Fact]
    public void WeightedUncontrollableArc_TransformationRespectsWeights()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var plant = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2, 2),
            new Arc(p2, t2, 2), new Arc(t2, p1)
        }, "Weighted");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0) });
        var uc = new[] { t1 };
        var gmec = new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 2);

        Assert.False(plant.AddMonitors(m0, gmec).IsAdmissible(uc));

        var res = plant.MakeAdmissible(m0, gmec, uc);

        Assert.True(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Equal(1, res.R2);
        AssertWeights(new Dictionary<Place, int> { [p1] = 2 }, res.R1);
        Assert.Equal(new Gmec(new Dictionary<Place, int> { [p1] = 2, [p2] = 1 }, 2), res.AdmissibleConstraint);

        var sup = res.Supervise();
        Assert.True(sup.IsAdmissible(uc));
        Assert.Equal(0u, sup.ControlledInitialMarking[sup.MonitorPlaces[0]]);

        var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 2000, out bool complete);
        Assert.True(complete);
        Assert.Equal(2, controlled.Count);
        foreach (var m in controlled)
            Assert.True(gmec.IsSatisfiedBy(m));
    }

    /// <summary>
    /// Negative constraint weight: -M(p1) &lt;= 0 (i.e. M(p1) &gt;= 0, trivially true) with uncontrollable
    /// t1: p1 -&gt; p2. The direct monitor would inhibit t1; the transformation yields the trivial constraint
    /// 0 &lt;= 0 with R1 = (1,0), R2 = 1, whose monitor has no arcs at all.
    /// </summary>
    [Fact]
    public void NegativeWeights_TransformsToTrivialConstraint()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var plant = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p1)
        }, "Signed");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0) });
        var uc = new[] { t1 };
        var gmec = new Gmec(new Dictionary<Place, int> { [p1] = -1 }, 0);

        Assert.False(plant.AddMonitors(m0, gmec).IsAdmissible(uc));

        var res = plant.MakeAdmissible(m0, gmec, uc);

        Assert.True(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Equal(1, res.R2);
        AssertWeights(new Dictionary<Place, int> { [p1] = 1 }, res.R1);
        Assert.Equal(new Gmec(new Dictionary<Place, int>(), 0), res.AdmissibleConstraint);
        Assert.Equal("0 <= 0", res.AdmissibleConstraint!.ToString());

        var sup = res.Supervise();
        Assert.True(sup.IsAdmissible(uc));
        var monitor = sup.MonitorPlaces[0];
        Assert.Equal(0u, sup.ControlledNet.Weight(monitor, t1));
        Assert.Equal(0u, sup.ControlledNet.Weight(t1, monitor));
        Assert.Equal(0u, sup.ControlledInitialMarking[monitor]);

        var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 2000, out bool complete);
        Assert.True(complete);
        foreach (var m in controlled)
            Assert.True(gmec.IsSatisfiedBy(m));
    }

    /// <summary>
    /// An uncontrollable source transition can fill the constrained place without bound, so no admissible
    /// transformation exists (Moody and Antsaklis 2000: the transformation may be infeasible).
    /// </summary>
    [Fact]
    public void UncontrollableSource_NoAdmissibleTransformation()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var tSrc = new PetriTransition("tSrc");
        var tOut = new PetriTransition("tOut");
        var plant = new PetriNet(new[]
        {
            new Arc(tSrc, p2),
            new Arc(p2, tOut), new Arc(tOut, p1)
        }, "Source");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0) });
        var gmec = new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 1);

        var res = plant.MakeAdmissible(m0, gmec, new[] { tSrc });

        Assert.False(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Null(res.AdmissibleConstraint);
        Assert.Equal(0, res.R2);
        Assert.Empty(res.R1);
        Assert.Throws<InvalidOperationException>(() => res.Supervise());
    }

    /// <summary>
    /// If the initial marking already violates the original constraint, no transformation can exist:
    /// L'*M0 &gt;= R2*L*M0 &gt;= R2*(b+1) &gt; b'.
    /// </summary>
    [Fact]
    public void InitialMarkingViolatesOriginal_NoTransformation()
    {
        var (plant, p1, p2, p3, p4, t1, t2, t3, t4) = BuildRing4();
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0), (p3, 0), (p4, 2) });
        var gmec = new Gmec(new Dictionary<Place, int> { [p4] = 1 }, 1);

        var res = plant.MakeAdmissible(m0, gmec, new[] { t2, t3 });

        Assert.False(res.IsFound);
        Assert.True(res.IsConclusive);
        Assert.Null(res.AdmissibleConstraint);
        Assert.Throws<InvalidOperationException>(() => res.Supervise());
    }

    /// <summary>
    /// AddAdmissibleMonitors transforms several constraints at once, passes already admissible ones through
    /// unchanged, and the controlled net satisfies every original constraint on all reachable markings.
    /// </summary>
    [Fact]
    public void AddAdmissibleMonitors_MultipleConstraints_EnforcesOriginals()
    {
        var (plant, p1, p2, p3, p4, t1, t2, t3, t4) = BuildRing4();
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 2), (p2, 0), (p3, 0), (p4, 0) });
        var uc = new[] { t2, t3 };
        var g1 = new Gmec(new Dictionary<Place, int> { [p4] = 1 }, 1);
        var g2 = new Gmec(new Dictionary<Place, int> { [p3] = 1 }, 1);
        var g3 = new Gmec(new Dictionary<Place, int> { [p1] = 1, [p2] = 1 }, 2); // already admissible

        var sup = plant.AddAdmissibleMonitors(m0, uc, null, g1, g2, g3);

        Assert.Equal(3, sup.MonitorPlaces.Count);
        Assert.True(sup.IsAdmissible(uc));
        Assert.Equal(new Gmec(new Dictionary<Place, int> { [p2] = 1, [p3] = 1, [p4] = 1 }, 1), sup.Constraints[0]);
        // For M(p3) <= 1 the minimum-cost transformation is not unique: both M(p2) + M(p3) <= 1
        // (R1 = (0,1,0,0)) and M(p2) + M(p3) + M(p4) <= 1 (R1 = (0,1,0,1)) attain the same ILP objective.
        var optimalForG2 = new[]
        {
            new Gmec(new Dictionary<Place, int> { [p2] = 1, [p3] = 1 }, 1),
            new Gmec(new Dictionary<Place, int> { [p2] = 1, [p3] = 1, [p4] = 1 }, 1)
        };
        Assert.Contains(sup.Constraints[1], optimalForG2);
        Assert.Equal(g3, sup.Constraints[2]);

        var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 2000, out bool complete);
        Assert.True(complete);
        foreach (var m in controlled)
        {
            Assert.True(g1.IsSatisfiedBy(m));
            Assert.True(g2.IsSatisfiedBy(m));
            Assert.True(g3.IsSatisfiedBy(m));
        }
    }

    /// <summary>
    /// AddAdmissibleMonitors throws when some constraint admits no admissible transformation.
    /// </summary>
    [Fact]
    public void AddAdmissibleMonitors_InfeasibleConstraint_Throws()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var tSrc = new PetriTransition("tSrc");
        var tOut = new PetriTransition("tOut");
        var plant = new PetriNet(new[]
        {
            new Arc(tSrc, p2),
            new Arc(p2, tOut), new Arc(tOut, p1)
        }, "Source");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0) });
        var gmec = new Gmec(new Dictionary<Place, int> { [p2] = 1 }, 1);

        Assert.Throws<InvalidOperationException>(
            () => plant.AddAdmissibleMonitors(m0, new[] { tSrc }, null, gmec));
    }

    /// <summary>
    /// Argument validation of MakeAdmissible and AddAdmissibleMonitors.
    /// </summary>
    [Fact]
    public void MakeAdmissible_ValidatesArguments()
    {
        var (plant, p1, p2, p3, p4, t1, t2, t3, t4) = BuildRing4();
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0), (p3, 0), (p4, 0) });
        var gmec = new Gmec(new Dictionary<Place, int> { [p4] = 1 }, 1);
        var uc = new[] { t2 };

        Assert.Throws<ArgumentNullException>(() => plant.MakeAdmissible(null!, gmec, uc));
        Assert.Throws<ArgumentNullException>(() => plant.MakeAdmissible(m0, null!, uc));
        Assert.Throws<ArgumentNullException>(() => plant.MakeAdmissible(m0, gmec, null!));
        Assert.Throws<ArgumentException>(() => plant.MakeAdmissible(m0, new Gmec(null!, 1), uc));
        Assert.Throws<ArgumentException>(() => plant.MakeAdmissible(m0, gmec, new PetriTransition[] { null! }));
        Assert.Throws<ArgumentException>(() => plant.MakeAdmissible(m0, gmec, uc, new PetriTransition[] { null! }));
        Assert.Throws<ArgumentOutOfRangeException>(() => plant.MakeAdmissible(m0, gmec, uc, null, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => plant.MakeAdmissible(m0, gmec, uc, null, -1));

        var omega = new PetriMarking(new (Place, uint?)[] { (p1, null) });
        Assert.Throws<ArgumentException>(() => plant.MakeAdmissible(omega, gmec, uc));

        Assert.Throws<ArgumentNullException>(() => plant.AddAdmissibleMonitors(m0, uc, null, (Gmec[])null!));
        Assert.Throws<ArgumentException>(() => plant.AddAdmissibleMonitors(m0, uc, null, new Gmec[] { null! }));
    }

    /// <summary>
    /// Seeded random property test on small pure nets: whenever a transformation is found it is admissible
    /// (MonitorResult.IsAdmissible), the controlled net's reachable markings all satisfy the ORIGINAL constraint,
    /// uncontrollable transitions enabled in the plant are never disabled by the monitor, the implication
    /// L'*M &lt;= b' =&gt; L*M &lt;= b holds on a box of markings, and conclusive infeasibility verdicts are
    /// cross-checked against a brute-force search over small R1/R2.
    /// </summary>
    [Fact]
    public void RandomSmallNets_TransformationIsAdmissibleSoundAndCrossChecked()
    {
        var rng = new Random(20261215);
        int found = 0, notFound = 0, transformedInadmissible = 0, identity = 0;

        for (int iter = 0; iter < 80; iter++)
        {
            int np = rng.Next(3, 5);
            int nt = rng.Next(3, 5);
            var places = Enumerable.Range(1, np).Select(i => new Place($"p{i}")).ToArray();
            var transitions = Enumerable.Range(1, nt).Select(i => new PetriTransition($"t{i}")).ToArray();

            // Pure nets by construction: at most one direction per (place, transition) pair.
            var arcs = new List<Arc>();
            foreach (var p in places)
            {
                foreach (var t in transitions)
                {
                    int roll = rng.Next(100);
                    if (roll < 22) arcs.Add(new Arc(p, t, (uint)(rng.Next(10) < 8 ? 1 : 2)));
                    else if (roll < 44) arcs.Add(new Arc(t, p, (uint)(rng.Next(10) < 8 ? 1 : 2)));
                }
            }
            if (arcs.Count == 0) continue;

            var net = new PetriNet(arcs, $"rand{iter}");
            var m0 = new PetriMarking(places.Select(p => (p, (uint)rng.Next(0, 3))));

            var lDict = new Dictionary<Place, int>();
            foreach (var p in places)
            {
                int w = rng.Next(-1, 3);
                if (w != 0) lDict[p] = w;
            }
            long lm0 = lDict.Sum(kvp => (long)kvp.Value * m0[kvp.Key]!.Value);
            int b = checked((int)lm0 + rng.Next(0, 3));
            var gmec = new Gmec(lDict, b);

            var uc = transitions.Where(_ => rng.Next(100) < 40).ToHashSet();
            var uo = transitions.Where(_ => rng.Next(100) < 30).ToHashSet();

            var res = net.MakeAdmissible(m0, gmec, uc, uo, maxNodes: 100_000);
            Assert.True(res.IsConclusive, $"Instance {iter}: solver node limit exhausted.");
            Assert.Same(gmec, res.OriginalConstraint);

            bool originalAdmissible = net.AddMonitors(m0, gmec).IsAdmissible(uc, uo);
            if (originalAdmissible)
            {
                Assert.True(res.IsFound, $"Instance {iter}: an already admissible constraint must transform trivially.");
                Assert.Equal(gmec, res.AdmissibleConstraint);
                Assert.Equal(1, res.R2);
                Assert.Empty(res.R1);
                identity++;
            }

            if (!res.IsFound)
            {
                notFound++;
                Assert.Null(res.AdmissibleConstraint);
                Assert.Equal(0, res.R2);
                AssertNoSmallTransformation(net, m0, gmec, uc, uo, maxWeight: 4, maxR2: 4);
                continue;
            }

            found++;
            if (!originalAdmissible) transformedInadmissible++;

            var sup = res.Supervise();
            Assert.True(sup.IsAdmissible(uc, uo), $"Instance {iter}: transformed monitors are not admissible.");
            Assert.True(res.AdmissibleConstraint!.IsSatisfiedBy(m0), $"Instance {iter}: M0 violates the transformed constraint.");

            // The core implication L'*M <= b' => L*M <= b on a box of markings.
            foreach (var m in BoxMarkings(places, 3))
                if (res.AdmissibleConstraint.IsSatisfiedBy(m))
                    Assert.True(gmec.IsSatisfiedBy(m), $"Instance {iter}: implication violated at {m}.");

            var plantPlaces = net.Places.ToArray();
            var m0Plant = Project(m0, plantPlaces);
            var controlled = ExploreReachable(sup.ControlledNet, sup.ControlledInitialMarking, 3000, out bool ctrlComplete);

            foreach (var m in controlled)
            {
                Assert.True(gmec.IsSatisfiedBy(m), $"Instance {iter}: original constraint violated at {m}.");
                Assert.True(res.AdmissibleConstraint.IsSatisfiedBy(m), $"Instance {iter}: transformed invariant broken at {m}.");

                var proj = Project(m, plantPlaces);
                foreach (var t in uc)
                    if (net.IsEnabled(proj, t))
                        Assert.True(sup.ControlledNet.IsEnabled(m, t),
                            $"Instance {iter}: monitor disables uncontrollable {t} at {m}.");
            }

            if (ctrlComplete)
            {
                var plantReach = ExploreReachable(net, m0Plant, 3000, out bool plantComplete);
                if (plantComplete)
                    foreach (var m in controlled)
                        Assert.Contains(Project(m, plantPlaces), plantReach);
            }
        }

        Assert.True(found > 0);
        Assert.True(notFound > 0);
        Assert.True(transformedInadmissible > 0);
        Assert.True(identity > 0);
    }
}
