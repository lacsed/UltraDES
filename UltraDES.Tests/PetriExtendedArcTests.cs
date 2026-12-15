#nullable enable
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriNet")]
public class PetriExtendedArcTests
{
    [Fact]
    public void InhibitorArc_PriorityScheduling_BlocksLowPriorityWhileHighPriorityWaiting()
    {
        // Classic priority scheduling with an inhibitor arc (Agerwala 1974; Murata 1989):
        // High-priority queue pHigh inhibits low-priority service transition tLow (threshold = 1).
        var pHigh = new Place("pHigh");
        var pLow = new Place("pLow");
        var pDoneHigh = new Place("pDoneHigh");
        var pDoneLow = new Place("pDoneLow");
        var tHigh = new PetriTransition("tHigh");
        var tLow = new PetriTransition("tLow");

        var baseNet = new PetriNet(
            new[]
            {
                new Arc(pHigh, tHigh),
                new Arc(tHigh, pDoneHigh),
                new Arc(pLow, tLow),
                new Arc(tLow, pDoneLow)
            },
            "Priority");

        var ext = new ExtendedPetriNet(
            baseNet,
            inhibitorArcs: new[] { new InhibitorArc(pHigh, tLow) });

        var m0 = new PetriMarking(new (Place, uint)[] { (pHigh, 2u), (pLow, 1u) });

        // With 2 high-priority jobs waiting, tLow is inhibited and only tHigh is enabled.
        Assert.True(ext.IsEnabled(m0, tHigh));
        Assert.False(ext.IsEnabled(m0, tLow));
        Assert.Equal(new[] { tHigh }, ext.EnabledTransitions(m0).ToArray());
        Assert.False(ext.TryFire(m0, tLow, out _));
        Assert.Throws<InvalidOperationException>(() => ext.Fire(m0, tLow));

        // After serving 1 high-priority job, pHigh still has 1 token -> tLow still inhibited.
        var m1 = ext.Fire(m0, tHigh);
        Assert.Equal(1u, m1[pHigh]);
        Assert.False(ext.IsEnabled(m1, tLow));

        // After serving the second high-priority job, pHigh is empty -> tLow becomes enabled.
        var m2 = ext.Fire(m1, tHigh);
        Assert.Equal(0u, m2[pHigh]);
        Assert.True(ext.IsEnabled(m2, tLow));

        var m3 = ext.Fire(m2, tLow);
        Assert.Equal(2u, m3[pDoneHigh]);
        Assert.Equal(1u, m3[pDoneLow]);
        Assert.Empty(ext.EnabledTransitions(m3));

        // Sequence firing matches step-by-step firing.
        var mSeq = ext.Fire(m0, new[] { tHigh, tHigh, tLow });
        Assert.Equal(m3, mSeq);

        // Total reachable markings: m0 -> m1 -> m2 -> m3 (linear forced order).
        var reachable = ext.Reachable(m0);
        Assert.Equal(4, reachable.Count);
        Assert.Contains(m3, reachable);
    }

    [Fact]
    public void InhibitorArc_GeneralizedThreshold_EnablesStrictlyBelowThreshold()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var baseNet = new PetriNet(new[] { new Arc(t, q) }, "Threshold");

        // Inhibitor threshold k = 3: enabled iff M(p) < 3.
        var arc = new InhibitorArc(p, t, threshold: 3u);
        var (ap, at, ak) = arc;
        Assert.Equal(p, ap);
        Assert.Equal(t, at);
        Assert.Equal(3u, ak);

        var ext = new ExtendedPetriNet(baseNet, inhibitorArcs: new[] { arc });

        Assert.True(ext.IsEnabled(new PetriMarking(new (Place, uint)[] { (p, 0u) }), t));
        Assert.True(ext.IsEnabled(new PetriMarking(new (Place, uint)[] { (p, 2u) }), t));
        Assert.False(ext.IsEnabled(new PetriMarking(new (Place, uint)[] { (p, 3u) }), t));
        Assert.False(ext.IsEnabled(new PetriMarking(new (Place, uint)[] { (p, 5u) }), t));
    }

    [Fact]
    public void ResetArc_EmptiesPlaceAfterNormalUpdate()
    {
        // Dufourd, Finkel & Schnoebelen (1998): reset arc empties place regardless of token count,
        // applied after ordinary arc updates.
        var pBuf = new Place("pBuf");
        var pAlarm = new Place("pAlarm");
        var tAdd = new PetriTransition("tAdd");
        var tReset = new PetriTransition("tReset");

        var baseNet = new PetriNet(
            new[]
            {
                new Arc(tAdd, pBuf, 2),
                // Even if tReset has an ordinary output arc to pBuf, the reset empties pBuf afterwards.
                new Arc(tReset, pBuf, 1),
                new Arc(tReset, pAlarm, 1)
            },
            "ResetDemo");

        var resetArc = new ResetArc(tReset, pBuf);
        var (rt, rp) = resetArc;
        Assert.Equal(tReset, rt);
        Assert.Equal(pBuf, rp);

        var ext = new ExtendedPetriNet(baseNet, resetArcs: new[] { resetArc });

        var m0 = new PetriMarking(new (Place, uint)[] { (pBuf, 5u) });
        var m1 = ext.Fire(m0, tAdd);
        Assert.Equal(7u, m1[pBuf]);

        var m2 = ext.Fire(m1, tReset);
        Assert.Equal(0u, m2[pBuf]);
        Assert.Equal(1u, m2[pAlarm]);
    }

    [Fact]
    public void ExtendedPetriNet_SupportsTransitionsOnlyInInhibitorOrResetArcs()
    {
        var p = new Place("p");
        var q = new Place("q");
        var tOrd = new PetriTransition("tOrd");
        var tOnlyReset = new PetriTransition("tOnlyReset");
        var tOnlyInhib = new PetriTransition("tOnlyInhib");

        var baseNet = new PetriNet(new[] { new Arc(tOrd, p) }, "Base");

        var ext = new ExtendedPetriNet(
            baseNet,
            inhibitorArcs: new[] { new InhibitorArc(p, tOnlyInhib, 1u) },
            resetArcs: new[] { new ResetArc(tOnlyReset, p) },
            capacities: new Dictionary<Place, uint> { [p] = 2u, [q] = 1u });

        Assert.Contains(tOrd, ext.Transitions);
        Assert.Contains(tOnlyReset, ext.Transitions);
        Assert.Contains(tOnlyInhib, ext.Transitions);
        Assert.Contains(q, ext.Places);

        var m0 = new PetriMarking(new (Place, uint)[] { (p, 2u) });
        // p is at capacity 2 -> tOrd disabled, tOnlyInhib disabled, tOnlyReset enabled.
        Assert.False(ext.IsEnabled(m0, tOrd));
        Assert.False(ext.IsEnabled(m0, tOnlyInhib));
        Assert.True(ext.IsEnabled(m0, tOnlyReset));

        // Firing tOnlyReset empties p to 0.
        var m1 = ext.Fire(m0, tOnlyReset);
        Assert.Equal(0u, m1[p]);
        Assert.True(ext.IsEnabled(m1, tOrd));
        Assert.True(ext.IsEnabled(m1, tOnlyInhib));

        // Firing tOnlyInhib (no ordinary arcs, no resets) leaves marking unchanged.
        var m2 = ext.Fire(m1, tOnlyInhib);
        Assert.Equal(m1, m2);

        // Unknown transition is never enabled.
        var tUnknown = new PetriTransition("tUnknown");
        Assert.False(ext.IsEnabled(m1, tUnknown));
        Assert.False(ext.TryFire(m1, tUnknown, out _));
        Assert.Throws<InvalidOperationException>(() => ext.Fire(m1, tUnknown));
    }

    [Fact]
    public void ExtendedPetriNet_ImplementsIDeterministicTransitionRelation()
    {
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var t = new PetriTransition("t");
        var baseNet = new PetriNet(new[] { new Arc(p0, t), new Arc(t, p1) }, "Rel");
        IDeterministicTransitionRelation<PetriMarking, PetriTransition> rel =
            new ExtendedPetriNet(baseNet, capacities: new Dictionary<Place, uint> { [p1] = 1u });

        Assert.Equal(new[] { t }, rel.Alphabet.ToArray());

        var m0 = new PetriMarking(new (Place, uint)[] { (p0, 2u), (p1, 0u) });
        Assert.Equal(new[] { t }, rel.Enabled(m0).ToArray());
        Assert.True(rel.TryStep(m0, t, out var m1));
        Assert.Equal(1u, m1![p0]);
        Assert.Equal(1u, m1[p1]);
        Assert.Single(rel.Successors(m0, t), m1);

        // Now p1 is at capacity 1 -> t disabled.
        Assert.Empty(rel.Enabled(m1));
        Assert.False(rel.TryStep(m1, t, out _));
        Assert.Empty(rel.Successors(m1, t));
    }

    [Fact]
    public void ExtendedPetriNet_RejectsOmegaMarkingsAndEnforcesReachableLimit()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var baseNet = new PetriNet(new[] { new Arc(t, p) }, "Unbounded");
        var ext = new ExtendedPetriNet(baseNet);

        var omega = new PetriMarking(new (Place, uint?)[] { (p, null) });
        Assert.Throws<ArgumentException>(() => ext.EnabledTransitions(omega));
        Assert.Throws<ArgumentException>(() => ext.IsEnabled(omega, t));
        Assert.Throws<ArgumentException>(() => ext.TryFire(omega, t, out _));
        Assert.Throws<ArgumentException>(() => ext.Fire(omega, t));
        Assert.Throws<ArgumentException>(() => ext.Fire(omega, new[] { t }));
        Assert.Throws<ArgumentException>(() => ext.Reachable(omega));

        var m0 = new PetriMarking(new (Place, uint)[] { (p, 0u) });
        var ex = Assert.Throws<StateSpaceLimitExceededException>(() => ext.Reachable(m0, maxMarkings: 5));
        Assert.Equal(5L, ex.Limit);

        // Validation on records and parameters.
        Assert.Throws<ArgumentOutOfRangeException>(() => new InhibitorArc(p, t, 0u));
        Assert.Throws<ArgumentNullException>(() => new InhibitorArc(null!, t));
        Assert.Throws<ArgumentNullException>(() => new ResetArc(t, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => ext.Reachable(m0, maxMarkings: 0));
    }

    [Fact]
    public void WithComplementaryPlaces_BoundedBufferTextbookExample_MatchesStrictCapacityNet()
    {
        // Classic finite-capacity producer-consumer buffer (Murata 1989 §II; Peterson 1981):
        // pBuf has capacity K = 3; tProd adds 1 token, tCons removes 1 token.
        var pProd = new Place("pProd");
        var pBuf = new Place("pBuf");
        var pCons = new Place("pCons");
        var tProd = new PetriTransition("tProd");
        var tCons = new PetriTransition("tCons");

        var net = new PetriNet(
            new[]
            {
                new Arc(pProd, tProd),
                new Arc(tProd, pProd),
                new Arc(tProd, pBuf),
                new Arc(pBuf, tCons),
                new Arc(pCons, tCons),
                new Arc(tCons, pCons)
            },
            "ProducerConsumer");

        var m0 = new PetriMarking(new (Place, uint)[] { (pProd, 1u), (pBuf, 1u), (pCons, 1u) });
        var caps = new Dictionary<Place, uint> { [pBuf] = 3u };

        var transformed = net.WithComplementaryPlaces(caps, m0, out var m0Comp);

        var pBufComp = new Place("pBuf'");
        Assert.Contains(pBufComp, transformed.Places);
        Assert.Equal(2u, m0Comp[pBufComp]); // K(pBuf) - M0(pBuf) = 3 - 1 = 2

        var capNet = new ExtendedPetriNet(net, capacities: caps);
        AssertCapacityEquivalence(net, capNet, transformed, caps, m0, m0Comp);
    }

    [Fact]
    public void WithComplementaryPlaces_SelfLoopNetChange_MatchesStrictCapacityRule()
    {
        // Tests all three self-loop delta cases: delta > 0, delta < 0, delta == 0.
        var p = new Place("p");
        var tGrow = new PetriTransition("tGrow");     // in=1, out=2 -> delta = +1
        var tShrink = new PetriTransition("tShrink"); // in=2, out=1 -> delta = -1
        var tKeep = new PetriTransition("tKeep");     // in=1, out=1 -> delta = 0

        var net = new PetriNet(
            new[]
            {
                new Arc(p, tGrow, 1), new Arc(tGrow, p, 2),
                new Arc(p, tShrink, 2), new Arc(tShrink, p, 1),
                new Arc(p, tKeep, 1), new Arc(tKeep, p, 1)
            },
            "SelfLoops");

        var m0 = new PetriMarking(new (Place, uint)[] { (p, 1u) });
        var caps = new Dictionary<Place, uint> { [p] = 3u };

        var transformed = net.WithComplementaryPlaces(caps, m0, out var m0Comp);
        var capNet = new ExtendedPetriNet(net, capacities: caps);

        AssertCapacityEquivalence(net, capNet, transformed, caps, m0, m0Comp);
    }

    [Fact]
    public void WithComplementaryPlaces_RandomPureNets_MatchesExtendedPetriNetStrictRule()
    {
        var rng = new Random(42071);

        for (var trial = 0; trial < 25; trial++)
        {
            var numPlaces = rng.Next(2, 5);
            var numTransitions = rng.Next(2, 5);
            var places = Enumerable.Range(0, numPlaces).Select(i => new Place($"p{i}")).ToArray();
            var transitions = Enumerable.Range(0, numTransitions).Select(i => new PetriTransition($"t{i}")).ToArray();

            var arcs = new List<Arc>();
            // Build pure nets: for each (p, t), at most one direction has an arc.
            foreach (var t in transitions)
            {
                var attached = false;
                foreach (var p in places)
                {
                    var roll = rng.Next(10);
                    if (roll < 3)
                    {
                        arcs.Add(new Arc(p, t, (uint)rng.Next(1, 3)));
                        attached = true;
                    }
                    else if (roll < 6)
                    {
                        arcs.Add(new Arc(t, p, (uint)rng.Next(1, 3)));
                        attached = true;
                    }
                }

                if (!attached)
                {
                    var p = places[rng.Next(numPlaces)];
                    arcs.Add(rng.Next(2) == 0 ? new Arc(p, t, 1u) : new Arc(t, p, 1u));
                }
            }

            var net = new PetriNet(arcs, $"RandomPure_{trial}");
            var caps = new Dictionary<Place, uint>();
            var m0Entries = new List<(Place, uint)>();

            // Constrain every place in the net so the state space is guaranteed finite.
            foreach (var p in net.Places)
            {
                var cap = (uint)rng.Next(2, 5);
                var init = (uint)rng.Next(0, (int)cap + 1);
                caps[p] = cap;
                m0Entries.Add((p, init));
            }

            var m0 = new PetriMarking(m0Entries);
            var transformed = net.WithComplementaryPlaces(caps, m0, out var m0Comp);
            var capNet = new ExtendedPetriNet(net, capacities: caps);

            AssertCapacityEquivalence(net, capNet, transformed, caps, m0, m0Comp);
        }
    }

    [Fact]
    public void WithComplementaryPlaces_ValidationFailures_ThrowExpectedExceptions()
    {
        var p = new Place("p");
        var pPrime = new Place("p'");
        var t = new PetriTransition("t");

        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, pPrime) }, "Collide");
        var m0 = new PetriMarking(new (Place, uint)[] { (p, 2u) });

        // Initial marking exceeds capacity.
        Assert.Throws<ArgumentException>(() =>
            net.WithComplementaryPlaces(new Dictionary<Place, uint> { [p] = 1u }, m0, out _));

        // Complement place name p' already exists in net.
        Assert.Throws<ArgumentException>(() =>
            net.WithComplementaryPlaces(new Dictionary<Place, uint> { [p] = 3u }, m0, out _));

        // Omega initial marking rejected.
        var omega = new PetriMarking(new (Place, uint?)[] { (p, null) });
        Assert.Throws<ArgumentException>(() =>
            net.WithComplementaryPlaces(new Dictionary<Place, uint> { [p] = 3u }, omega, out _));

        // Null checks.
        Assert.Throws<ArgumentNullException>(() => net.WithComplementaryPlaces(null!, m0, out _));
        Assert.Throws<ArgumentNullException>(() =>
            net.WithComplementaryPlaces(new Dictionary<Place, uint>(), null!, out _));
    }

    private static void AssertCapacityEquivalence(
        PetriNet originalNet,
        ExtendedPetriNet capNet,
        PetriNet transformedNet,
        IReadOnlyDictionary<Place, uint> capacities,
        PetriMarking m0,
        PetriMarking m0Comp)
    {
        var originalPlaces = originalNet.Places.ToArray();

        PetriMarking Project(PetriMarking full) =>
            new PetriMarking(originalPlaces.Select(p => (p, full[p]!.Value)));

        // Synchronized BFS verifying identical reachable markings, identical enabled transition sets,
        // identical firing transitions, and the complementary place invariant M(p) + M(p') == K(p).
        var visitedCap = new HashSet<PetriMarking> { m0 };
        var visitedComp = new HashSet<PetriMarking> { m0Comp };
        var queue = new Queue<(PetriMarking CapM, PetriMarking CompM)>();
        queue.Enqueue((m0, m0Comp));

        while (queue.Count > 0)
        {
            var (capM, compM) = queue.Dequeue();

            Assert.Equal(Project(capM), Project(compM));

            foreach (var (p, cap) in capacities)
            {
                var pComp = new Place(p.ToString() + "'");
                Assert.Equal(cap, compM[p]!.Value + compM[pComp]!.Value);
            }

            var capEnabled = capNet.EnabledTransitions(capM).OrderBy(t => t.ToString(), StringComparer.Ordinal).ToArray();
            var compEnabled = transformedNet.EnabledTransitions(compM).OrderBy(t => t.ToString(), StringComparer.Ordinal).ToArray();
            Assert.Equal(capEnabled, compEnabled);

            foreach (var t in capEnabled)
            {
                var nextCap = capNet.Fire(capM, t);
                var nextComp = transformedNet.Fire(compM, t);

                Assert.Equal(Project(nextCap), Project(nextComp));

                var addedCap = visitedCap.Add(nextCap);
                var addedComp = visitedComp.Add(nextComp);
                Assert.Equal(addedCap, addedComp);

                if (addedCap)
                    queue.Enqueue((nextCap, nextComp));
            }
        }

        // Cross-check against ExtendedPetriNet.Reachable.
        var reachableCap = capNet.Reachable(m0);
        Assert.Equal(visitedCap.Count, reachableCap.Count);
        Assert.True(visitedCap.SetEquals(reachableCap));
    }
}
