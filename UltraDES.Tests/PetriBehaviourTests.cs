#nullable enable
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for Petri net behavioural analysis: <see cref="PetriReachabilityGraph"/>,
/// <see cref="PetriNet.ReachabilityGraph(PetriMarking, int)"/>, boundedness, Murata L0–L4 liveness,
/// deadlocks, reversibility, and home markings — on classic textbook nets and 80 seeded random nets
/// cross-checked against brute-force BFS and full reachability matrices.
/// </summary>
[Trait("Area", "PetriBehaviour")]
public class PetriBehaviourTests
{
    private static string Key(PetriMarking m, Place[] places) =>
        string.Join(",", places.Select(p => m[p]?.ToString() ?? "w"));

    private static PetriMarking Mk(Place[] places, params uint[] tokens) =>
        new(places.Select((p, i) => (p, tokens[i])).ToArray());

    // ------------------------------------------------------------ ReachabilityGraph & IFiniteTransitionSystem

    [Fact]
    public void ReachabilityGraph_BoundedCycle_ExposesGraphAndTransitionSystemInterfaces()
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
        var rg = net.ReachabilityGraph(m0);

        Assert.Same(net, rg.Net);
        Assert.Equal("Cycle", rg.Name);
        Assert.Equal(m0, rg.Initial);
        Assert.Equal(3, rg.MarkingCount);
        Assert.Equal(4, rg.EdgeCount);
        Assert.Equal(new[] { "2,0", "1,1", "0,2" }, rg.Markings.Select(m => Key(m, places)).ToArray());

        // Lookup works even with omitted zero-token places.
        var sparseM0 = new PetriMarking(new[] { (p1, 2u) });
        Assert.True(rg.ContainsMarking(sparseM0));
        Assert.True(rg.IsMarked(sparseM0));
        Assert.False(rg.ContainsMarking(Mk(places, 3, 0)));
        Assert.False(rg.IsMarked(Mk(places, 3, 0)));

        Assert.True(rg.TryGetSuccessor(sparseM0, t1, out var next));
        Assert.Equal(Mk(places, 1, 1), next);
        Assert.False(rg.TryGetSuccessor(sparseM0, t2, out _));
        Assert.Equal(new[] { Mk(places, 1, 1) }, rg.Successors(sparseM0, t1).ToArray());
        Assert.Empty(rg.Successors(sparseM0, t2));
        Assert.Equal(new[] { t1 }, rg.Enabled(sparseM0));
        Assert.Single(rg.OutgoingEdges(sparseM0));

        // IFiniteTransitionSystem & IDeterministicTransitionSystem contract.
        IFiniteTransitionSystem<PetriMarking, PetriTransition> fts = rg;
        Assert.Equal("Cycle", fts.Name);
        Assert.Equal(new[] { m0 }, fts.InitialStates.ToArray());
        Assert.Equal(new[] { t1, t2 }, fts.Alphabet.ToArray());
        Assert.Equal(3, fts.States.Count());
        Assert.Equal(4, fts.Edges.Count());
        Assert.All(fts.States, s => Assert.True(fts.IsMarked(s)));
        Assert.Equal(new[] { t1, t2 }, fts.Enabled(Mk(places, 1, 1)).ToArray());
        Assert.Equal(new[] { Mk(places, 0, 2) }, fts.Successors(Mk(places, 1, 1), t1).ToArray());

        IDeterministicTransitionSystem<PetriMarking, PetriTransition> dts = rg;
        Assert.Equal(m0, dts.InitialState);
        Assert.True(dts.TryStep(Mk(places, 1, 1), t2, out var back));
        Assert.Equal(m0, back);
    }

    [Fact]
    public void ReachabilityGraph_LimitAndValidation()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var cycle = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p1),
        }, "Cycle3");
        var m0 = Mk(new[] { p1, p2 }, 2, 0);

        // Exact limit succeeds; smaller limit fails.
        Assert.True(cycle.TryReachabilityGraph(m0, 3, out var exact));
        Assert.Equal(3, exact!.MarkingCount);

        Assert.False(cycle.TryReachabilityGraph(m0, 2, out var tooSmall));
        Assert.Null(tooSmall);
        var ex = Assert.Throws<StateSpaceLimitExceededException>(() => cycle.ReachabilityGraph(m0, 2));
        Assert.Equal(2, ex.Limit);

        // Unbounded net exceeds limit.
        var gen = new PetriNet(new[] { new Arc(p1, t1), new Arc(t1, p1), new Arc(t1, p2) }, "Gen");
        Assert.Throws<StateSpaceLimitExceededException>(() => gen.ReachabilityGraph(m0, 20));
        Assert.False(gen.TryReachabilityGraph(m0, 20, out var genGraph));
        Assert.Null(genGraph);

        // Omega initial marking rejected.
        var omegaM0 = new PetriMarking(new (Place, uint?)[] { (p1, null), (p2, 0u) });
        Assert.Throws<ArgumentException>(() => cycle.ReachabilityGraph(omegaM0));
        Assert.Throws<ArgumentException>(() => cycle.TryReachabilityGraph(omegaM0, out _));

        // Null and non-positive limit validation.
        Assert.Throws<ArgumentNullException>(() => cycle.ReachabilityGraph(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => cycle.ReachabilityGraph(m0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => cycle.TryReachabilityGraph(m0, -5, out _));
    }

    // ------------------------------------------------------------ Textbook nets: Murata Fig. 11, Mutex, Producer-Consumer, Dining Philosophers

    [Fact]
    public void Murata1989_Fig11_LivenessAndBounds()
    {
        // T. Murata, "Petri nets: Properties, analysis and applications", Proc. IEEE 77(4):541-580, 1989,
        // Fig. 11 (p. 549): classic net with transitions illustrating L0 (t0), strictly L1 (t1),
        // strictly L2 (t2), and strictly L3 (t3). Because strictly L2 requires unboundedness (p2),
        // our coverability analysis proves t0 is L0Dead and reports Unknown for t1, t2, t3.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var p4 = new Place("p4");
        var t0 = new PetriTransition("t0");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");

        var net = new PetriNet(new[]
        {
            // t3: p1 -> p1 + p2 (unbounded generator while token is in p1)
            new Arc(p1, t3), new Arc(t3, p1), new Arc(t3, p2),
            // t1: p1 -> p3 (fires at most once; disables t3 permanently)
            new Arc(p1, t1), new Arc(t1, p3),
            // t2: p2 + p3 -> p3 (can fire k times after t3 fired k times and t1 fired once)
            new Arc(p2, t2), new Arc(p3, t2), new Arc(t2, p3),
            // t0: p1 + p3 -> p4 (dead because M(p1) + M(p3) = 1 is an invariant)
            new Arc(p1, t0), new Arc(p3, t0), new Arc(t0, p4),
        }, "MurataFig11");

        var m0 = Mk(new[] { p1, p2, p3, p4 }, 1, 0, 0, 0);

        Assert.False(net.IsBounded(m0));
        Assert.Equal(1u, net.Bound(m0, p1));
        Assert.Null(net.Bound(m0, p2));
        Assert.Equal(1u, net.Bound(m0, p3));
        Assert.Equal(0u, net.Bound(m0, p4));
        Assert.Null(net.Bound(m0));
        Assert.False(net.IsSafe(m0));

        var levels = net.LivenessLevels(m0);
        Assert.Equal(LivenessLevel.L0Dead, levels[t0]);
        Assert.Equal(LivenessLevel.Unknown, levels[t1]);
        Assert.Equal(LivenessLevel.Unknown, levels[t2]);
        Assert.Equal(LivenessLevel.Unknown, levels[t3]);
        Assert.Equal(LivenessLevel.L0Dead, net.Liveness(m0, t0));
        Assert.Equal(LivenessLevel.Unknown, net.Liveness(m0, t3));

        // Since t0 is provably dead, the net is provably NOT live even though it is unbounded.
        Assert.False(net.IsLive(m0));

        // After firing t1 from m0 (with p2 = 0), (0, 0, 1, 0) is a reachable deadlock!
        Assert.False(net.IsDeadlockFree(m0));
        Assert.Null(net.IsReversible(m0));
        Assert.False(net.TryHomeMarkings(m0, out var hm));
        Assert.Null(hm);
        Assert.Throws<NotSupportedException>(() => net.HomeMarkings(m0));
    }

    [Fact]
    public void BoundedNet_ExhibitsL0Dead_L1_L3_And_L4Live_Simultaneously()
    {
        // Bounded net combining all levels achievable on a finite reachability graph (recall L2 = L3 on finite graphs):
        // - tDead   : requires pA and pB simultaneously (mutually exclusive) -> L0Dead
        // - tInit   : moves token from pStart to pChoice (fires once) -> L1
        // - tPickA  : moves token from pChoice to pA (fires at most once) -> L1
        // - tPickB  : moves token from pChoice to pB (fires at most once) -> L1
        // - tLoopA  : self-loop on pA (infinitely often in terminal SCC A, dead in B) -> L3
        // - tLoopB  : self-loop on pB (infinitely often in terminal SCC B, dead in A) -> L3
        // - tAlways : self-loop on independent marked place pAlways (present in every terminal SCC) -> L4Live
        var pStart = new Place("pStart");
        var pChoice = new Place("pChoice");
        var pA = new Place("pA");
        var pB = new Place("pB");
        var pAlways = new Place("pAlways");
        var pSink = new Place("pSink");

        var tDead = new PetriTransition("tDead");
        var tInit = new PetriTransition("tInit");
        var tPickA = new PetriTransition("tPickA");
        var tPickB = new PetriTransition("tPickB");
        var tLoopA = new PetriTransition("tLoopA");
        var tLoopB = new PetriTransition("tLoopB");
        var tAlways = new PetriTransition("tAlways");

        var net = new PetriNet(new[]
        {
            new Arc(pStart, tInit), new Arc(tInit, pChoice),
            new Arc(pChoice, tPickA), new Arc(tPickA, pA),
            new Arc(pChoice, tPickB), new Arc(tPickB, pB),
            new Arc(pA, tLoopA), new Arc(tLoopA, pA),
            new Arc(pB, tLoopB), new Arc(tLoopB, pB),
            new Arc(pAlways, tAlways), new Arc(tAlways, pAlways),
            new Arc(pA, tDead), new Arc(pB, tDead), new Arc(tDead, pSink),
        }, "AllBoundedLevels");

        var m0 = Mk(new[] { pStart, pChoice, pA, pB, pAlways, pSink }, 1, 0, 0, 0, 1, 0);

        Assert.True(net.IsBounded(m0));
        Assert.True(net.IsSafe(m0));
        Assert.True(net.IsDeadlockFree(m0));
        Assert.Empty(net.Deadlocks(m0));
        Assert.False(net.IsReversible(m0));

        // Two disjoint terminal SCCs ({pA, pAlways} and {pB, pAlways}) -> no home markings.
        Assert.Empty(net.HomeMarkings(m0));
        Assert.True(net.TryHomeMarkings(m0, out var home));
        Assert.Empty(home!);

        var levels = net.LivenessLevels(m0);
        Assert.Equal(LivenessLevel.L0Dead, levels[tDead]);
        Assert.Equal(LivenessLevel.L1, levels[tInit]);
        Assert.Equal(LivenessLevel.L1, levels[tPickA]);
        Assert.Equal(LivenessLevel.L1, levels[tPickB]);
        Assert.Equal(LivenessLevel.L3, levels[tLoopA]);
        Assert.Equal(LivenessLevel.L3, levels[tLoopB]);
        Assert.Equal(LivenessLevel.L4Live, levels[tAlways]);
        Assert.False(net.IsLive(m0));

        Assert.Throws<ArgumentException>(() => net.Liveness(m0, new PetriTransition("nonexistent")));
    }

    [Fact]
    public void MutualExclusion_IsSafeLiveDeadlockFreeAndReversible()
    {
        // Classic two-process mutual exclusion sharing a single binary semaphore (Murata 1989).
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
            new Arc(crit2, exit2), new Arc(exit2, idle2), new Arc(exit2, mutex),
        }, "Mutex");

        var m0 = Mk(new[] { idle1, crit1, idle2, crit2, mutex }, 1, 0, 1, 0, 1);

        var rg = net.ReachabilityGraph(m0);
        Assert.Equal(3, rg.MarkingCount); // (idle1,idle2,mutex), (crit1,idle2), (idle1,crit2)
        Assert.True(net.IsBounded(m0));
        Assert.True(net.IsSafe(m0));
        Assert.Equal(1u, net.Bound(m0));
        Assert.True(net.IsLive(m0));
        Assert.All(net.LivenessLevels(m0).Values, lvl => Assert.Equal(LivenessLevel.L4Live, lvl));
        Assert.True(net.IsDeadlockFree(m0));
        Assert.Empty(net.Deadlocks(m0));
        Assert.True(net.IsReversible(m0));
        Assert.Equal(3, net.HomeMarkings(m0).Count);
    }

    [Fact]
    public void ProducerConsumer_BoundedBuffer_HasExactPlaceBoundsAndIsLive()
    {
        // Producer-consumer with bounded buffer of capacity K = 3.
        var prodReady = new Place("prodReady");
        var prodItem = new Place("prodItem");
        var buffer = new Place("buffer");
        var freeSlots = new Place("freeSlots");
        var consReady = new Place("consReady");
        var consItem = new Place("consItem");

        var produce = new PetriTransition("produce");
        var put = new PetriTransition("put");
        var get = new PetriTransition("get");
        var consume = new PetriTransition("consume");

        var net = new PetriNet(new[]
        {
            new Arc(prodReady, produce), new Arc(produce, prodItem),
            new Arc(prodItem, put), new Arc(freeSlots, put), new Arc(put, buffer), new Arc(put, prodReady),
            new Arc(buffer, get), new Arc(consReady, get), new Arc(get, freeSlots), new Arc(get, consItem),
            new Arc(consItem, consume), new Arc(consume, consReady),
        }, "ProducerConsumer");

        var m0 = Mk(new[] { prodReady, prodItem, buffer, freeSlots, consReady, consItem }, 1, 0, 0, 3, 1, 0);

        Assert.True(net.IsBounded(m0));
        Assert.False(net.IsSafe(m0));
        Assert.False(net.IsKBounded(m0, 2));
        Assert.True(net.IsKBounded(m0, 3));
        Assert.Equal(3u, net.Bound(m0));
        Assert.Equal(3u, net.Bound(m0, buffer));
        Assert.Equal(3u, net.Bound(m0, freeSlots));
        Assert.Equal(1u, net.Bound(m0, prodReady));
        Assert.Equal(1u, net.Bound(m0, consReady));
        Assert.True(net.IsLive(m0));
        Assert.True(net.IsDeadlockFree(m0));
        Assert.True(net.IsReversible(m0));
    }

    private static (PetriNet net, PetriMarking m0, Place[] places) BuildDiningPhilosophers(int n, bool asymmetric)
    {
        var think = Enumerable.Range(0, n).Select(i => new Place($"think{i}")).ToArray();
        var hold1 = Enumerable.Range(0, n).Select(i => new Place($"hold1_{i}")).ToArray();
        var eat = Enumerable.Range(0, n).Select(i => new Place($"eat{i}")).ToArray();
        var fork = Enumerable.Range(0, n).Select(i => new Place($"fork{i}")).ToArray();

        var arcs = new List<Arc>();
        for (int i = 0; i < n; i++)
        {
            int left = i;
            int right = (i + 1) % n;
            int first = (asymmetric && i == n - 1) ? right : left;
            int second = (asymmetric && i == n - 1) ? left : right;

            var pick1 = new PetriTransition($"pick1_{i}");
            var pick2 = new PetriTransition($"pick2_{i}");
            var release = new PetriTransition($"release_{i}");

            arcs.Add(new Arc(think[i], pick1));
            arcs.Add(new Arc(fork[first], pick1));
            arcs.Add(new Arc(pick1, hold1[i]));

            arcs.Add(new Arc(hold1[i], pick2));
            arcs.Add(new Arc(fork[second], pick2));
            arcs.Add(new Arc(pick2, eat[i]));

            arcs.Add(new Arc(eat[i], release));
            arcs.Add(new Arc(release, think[i]));
            arcs.Add(new Arc(release, fork[first]));
            arcs.Add(new Arc(release, fork[second]));
        }

        var net = new PetriNet(arcs, asymmetric ? $"PhilAsym{n}" : $"PhilSym{n}");
        var allPlaces = think.Concat(hold1).Concat(eat).Concat(fork).ToArray();
        var m0 = new PetriMarking(
            think.Select(p => (p, 1u))
                 .Concat(hold1.Select(p => (p, 0u)))
                 .Concat(eat.Select(p => (p, 0u)))
                 .Concat(fork.Select(p => (p, 1u)))
                 .ToArray());

        return (net, m0, allPlaces);
    }

    [Fact]
    public void DiningPhilosophers3_SymmetricHasSingleDeadlock_AsymmetricIsLiveAndReversible()
    {
        var (symNet, symM0, symPlaces) = BuildDiningPhilosophers(3, asymmetric: false);
        Assert.True(symNet.IsBounded(symM0));
        Assert.True(symNet.IsSafe(symM0));
        Assert.False(symNet.IsDeadlockFree(symM0));
        Assert.False(symNet.IsLive(symM0));
        Assert.False(symNet.IsReversible(symM0));

        var deadlocks = symNet.Deadlocks(symM0);
        var dead = Assert.Single(deadlocks);
        // Deadlock marking: every philosopher holds their left fork (hold1_i = 1, all forks = 0).
        foreach (var p in symPlaces)
        {
            uint expected = p.ToString()!.StartsWith("hold1_", StringComparison.Ordinal) ? 1u : 0u;
            Assert.Equal(expected, dead[p]);
        }

        // In symmetric 3-philosophers, the deadlock state is reachable from every reachable state,
        // making it the unique terminal SCC and therefore the unique home marking.
        var symHome = symNet.HomeMarkings(symM0);
        Assert.Equal(new[] { dead }, symHome.ToArray());

        // Asymmetric version: philosopher 2 picks right fork first -> deadlock-free, live, reversible!
        var (asymNet, asymM0, _) = BuildDiningPhilosophers(3, asymmetric: true);
        Assert.True(asymNet.IsBounded(asymM0));
        Assert.True(asymNet.IsSafe(asymM0));
        Assert.True(asymNet.IsDeadlockFree(asymM0));
        Assert.Empty(asymNet.Deadlocks(asymM0));
        Assert.True(asymNet.IsLive(asymM0));
        Assert.True(asymNet.IsReversible(asymM0));
        Assert.Equal(asymNet.ReachabilityGraph(asymM0).MarkingCount, asymNet.HomeMarkings(asymM0).Count);
    }

    [Fact]
    public void TransientPrefixToCycle_NonReversibleWithNonEmptyHomeMarkings()
    {
        // p0(1) -t0-> p1 -t1-> p2 -t2-> p1
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t0 = new PetriTransition("t0");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p0, t0), new Arc(t0, p1),
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p1),
        }, "TransientPrefix");

        var places = new[] { p0, p1, p2 };
        var m0 = Mk(places, 1, 0, 0);

        Assert.True(net.IsBounded(m0));
        Assert.True(net.IsDeadlockFree(m0));
        Assert.False(net.IsReversible(m0));
        Assert.Equal(LivenessLevel.L1, net.Liveness(m0, t0));
        Assert.Equal(LivenessLevel.L4Live, net.Liveness(m0, t1));
        Assert.Equal(LivenessLevel.L4Live, net.Liveness(m0, t2));
        Assert.False(net.IsLive(m0));

        var home = net.HomeMarkings(m0).Select(m => Key(m, places)).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "0,0,1", "0,1,0" }, home);
    }

    [Fact]
    public void UnboundedNets_DeadlockFreeAndUnknownSemantics()
    {
        var p = new Place("p");
        var q = new Place("q");
        var tGen = new PetriTransition("tGen");
        var gen = new PetriNet(new[] { new Arc(p, tGen), new Arc(tGen, p), new Arc(tGen, q) }, "UnbGen");
        var m0 = Mk(new[] { p, q }, 1, 0);

        Assert.False(gen.IsBounded(m0));
        Assert.Null(gen.Bound(m0));
        Assert.Equal(1u, gen.Bound(m0, p));
        Assert.Null(gen.Bound(m0, q));
        Assert.Equal(LivenessLevel.Unknown, gen.Liveness(m0, tGen));
        Assert.Null(gen.IsLive(m0));
        Assert.Null(gen.IsDeadlockFree(m0));
        Assert.Null(gen.IsDeadlockFree(m0, 50));
        Assert.Null(gen.IsReversible(m0));
        Assert.False(gen.TryHomeMarkings(m0, out var home));
        Assert.Null(home);
        Assert.Throws<NotSupportedException>(() => gen.HomeMarkings(m0));
        Assert.Throws<StateSpaceLimitExceededException>(() => gen.Deadlocks(m0, 50));

        // Unbounded net with an unconditionally enabled source transition is guaranteed deadlock-free.
        var tSrc = new PetriTransition("tSrc");
        var srcNet = new PetriNet(new[] { new Arc(tSrc, p) }, "UnbSource");
        Assert.True(srcNet.IsDeadlockFree(Mk(new[] { p }, 0)));
        Assert.True(srcNet.IsDeadlockFree(Mk(new[] { p }, 0), 5));

        // Unbounded net with a reachable deadlock returns false for IsDeadlockFree.
        var done = new Place("done");
        var tStop = new PetriTransition("tStop");
        var genWithDeadlock = new PetriNet(new[]
        {
            new Arc(p, tGen), new Arc(tGen, p), new Arc(tGen, q),
            new Arc(p, tStop), new Arc(tStop, done),
        }, "UnbWithDeadlock");
        Assert.False(genWithDeadlock.IsDeadlockFree(Mk(new[] { p, q, done }, 1, 0, 0)));

        // Isolated place bound returns its initial value.
        var isolated = new Place("isolated");
        var mWithIso = new PetriMarking(new[] { (p, 1u), (q, 0u), (isolated, 7u) });
        Assert.Equal(7u, gen.Bound(mWithIso, isolated));
    }

    [Fact]
    public void DeepLinearChain_IterativeTarjanDoesNotOverflowStack()
    {
        // 5,001 reachable markings in a single linear chain -> tests iterative Tarjan SCC depth.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p1, t), new Arc(t, p2) }, "DeepChain");
        var m0 = Mk(new[] { p1, p2 }, 5000, 0);

        var rg = net.ReachabilityGraph(m0);
        Assert.Equal(5001, rg.MarkingCount);
        Assert.Equal(5000, rg.EdgeCount);
        Assert.Equal(LivenessLevel.L1, net.Liveness(m0, t));
        Assert.False(net.IsReversible(m0));
        Assert.False(net.IsDeadlockFree(m0));

        var dead = Assert.Single(net.Deadlocks(m0));
        Assert.Equal(Mk(new[] { p1, p2 }, 0, 5000), dead);
        Assert.Equal(new[] { dead }, net.HomeMarkings(m0).ToArray());
    }

    [Fact]
    public void EmptyNet_BehaviouralPropertiesAreConsistent()
    {
        var net = new PetriNet(Array.Empty<Arc>(), "Empty");
        var m0 = new PetriMarking(Array.Empty<(Place, uint)>());

        Assert.True(net.IsBounded(m0));
        Assert.Equal(0u, net.Bound(m0));
        Assert.True(net.IsSafe(m0));
        Assert.True(net.IsKBounded(m0, 0));
        Assert.Empty(net.LivenessLevels(m0));
        Assert.True(net.IsLive(m0));
        Assert.False(net.IsDeadlockFree(m0));
        Assert.Single(net.Deadlocks(m0));
        Assert.True(net.IsReversible(m0));
        Assert.Single(net.HomeMarkings(m0));
    }

    [Fact]
    public void BoundedNetExceedingMaxMarkings_DegradesGracefullyAndValidatesArguments()
    {
        // Bounded net with 6 markings (p1: 5..0) plus a dead transition tDead.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var pDead = new Place("pDead");
        var tStep = new PetriTransition("tStep");
        var tDead = new PetriTransition("tDead");
        var net = new PetriNet(new[]
        {
            new Arc(p1, tStep), new Arc(tStep, p2),
            new Arc(pDead, tDead), new Arc(tDead, p2),
        }, "TruncatedBounded");
        var m0 = Mk(new[] { p1, p2, pDead }, 5, 0, 0);

        // With maxMarkings = 2, RG exploration is truncated, yet coverability still proves tDead is L0Dead.
        var levels = net.LivenessLevels(m0, maxMarkings: 2);
        Assert.Equal(LivenessLevel.L0Dead, levels[tDead]);
        Assert.Equal(LivenessLevel.Unknown, levels[tStep]);
        Assert.False(net.IsLive(m0, maxMarkings: 2));
        Assert.Null(net.IsReversible(m0, maxMarkings: 2));
        Assert.Null(net.IsDeadlockFree(m0, maxMarkings: 2));
        Assert.False(net.TryHomeMarkings(m0, maxMarkings: 2, out var hm));
        Assert.Null(hm);
        Assert.Throws<StateSpaceLimitExceededException>(() => net.HomeMarkings(m0, maxMarkings: 2));

        // Same net without tDead -> truncated IsLive returns null.
        var noDeadNet = new PetriNet(new[] { new Arc(p1, tStep), new Arc(tStep, p2) }, "TruncatedNoDead");
        var m0Small = Mk(new[] { p1, p2 }, 5, 0);
        Assert.Null(noDeadNet.IsLive(m0Small, maxMarkings: 2));
        Assert.False(noDeadNet.IsDeadlockFree(m0Small, maxMarkings: 6));

        // Omega & null validation across behavioural methods.
        var omega = new PetriMarking(new (Place, uint?)[] { (p1, null), (p2, 0u), (pDead, 0u) });
        Assert.Throws<ArgumentException>(() => net.Liveness(omega, tStep));
        Assert.Throws<ArgumentException>(() => net.LivenessLevels(omega));
        Assert.Throws<ArgumentException>(() => net.IsLive(omega));
        Assert.Throws<ArgumentException>(() => net.Deadlocks(omega));
        Assert.Throws<ArgumentException>(() => net.IsDeadlockFree(omega));
        Assert.Throws<ArgumentException>(() => net.IsDeadlockFree(omega, 10));
        Assert.Throws<ArgumentException>(() => net.IsReversible(omega));
        Assert.Throws<ArgumentException>(() => net.HomeMarkings(omega));
        Assert.Throws<ArgumentException>(() => net.TryHomeMarkings(omega, out _));

        Assert.Throws<ArgumentNullException>(() => net.IsBounded(null!));
        Assert.Throws<ArgumentNullException>(() => net.Bound(null!));
        Assert.Throws<ArgumentNullException>(() => net.Bound(null!, p1));
        Assert.Throws<ArgumentNullException>(() => net.Bound(m0, null!));
        Assert.Throws<ArgumentNullException>(() => net.IsKBounded(null!, 1));
        Assert.Throws<ArgumentNullException>(() => net.IsSafe(null!));
        Assert.Throws<ArgumentNullException>(() => net.Liveness(m0, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.IsDeadlockFree(m0, 0));
    }

    // ------------------------------------------------------------ Random nets cross-checked against brute force

    private static (PetriNet net, Place[] places, PetriTransition[] transitions, PetriMarking m0) RandomNet(int seed)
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

        var net = new PetriNet(arcs, $"Beh_{seed}");
        var netPlaces = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray();
        var netTransitions = net.Transitions.OrderBy(t => t.ToString(), StringComparer.Ordinal).ToArray();
        var m0 = new PetriMarking(netPlaces.Select(p => (p, (uint)rng.Next(0, 3))).ToArray());
        return (net, netPlaces, netTransitions, m0);
    }

    private static (List<PetriMarking> states, List<(int Src, PetriTransition Tr, int Dst)> edges, bool complete)
        BruteForceGraph(PetriNet net, Place[] places, PetriMarking m0, int maxStates)
    {
        var normalizedM0 = new PetriMarking(places.Select(p => (p, m0[p])).ToArray());
        var states = new List<PetriMarking> { normalizedM0 };
        var idByKey = new Dictionary<string, int> { [Key(normalizedM0, places)] = 0 };
        var edges = new List<(int Src, PetriTransition Tr, int Dst)>();
        var queue = new Queue<int>();
        queue.Enqueue(0);

        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            foreach (var t in net.EnabledTransitions(states[u]))
            {
                var next = new PetriMarking(places.Select(p => (p, net.Fire(states[u], t)[p])).ToArray());
                string k = Key(next, places);
                if (!idByKey.TryGetValue(k, out int v))
                {
                    if (states.Count >= maxStates)
                        return (states, edges, false);
                    v = states.Count;
                    states.Add(next);
                    idByKey[k] = v;
                    queue.Enqueue(v);
                }
                edges.Add((u, t, v));
            }
        }

        return (states, edges, true);
    }

    private static bool[,] BruteForceReachabilityMatrix(int n, List<(int Src, PetriTransition Tr, int Dst)> edges)
    {
        var adj = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var (u, _, v) in edges)
            adj[u].Add(v);

        var reach = new bool[n, n];
        var queue = new Queue<int>();
        for (int s = 0; s < n; s++)
        {
            reach[s, s] = true;
            queue.Enqueue(s);
            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                foreach (int v in adj[u])
                {
                    if (!reach[s, v])
                    {
                        reach[s, v] = true;
                        queue.Enqueue(v);
                    }
                }
            }
        }
        return reach;
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 80).Select(i => new object[] { 9100 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void BehaviouralProperties_MatchBruteForceOnRandomNets(int seed)
    {
        var (net, places, transitions, m0) = RandomNet(seed);
        var (states, edges, complete) = BruteForceGraph(net, places, m0, maxStates: 600);

        if (complete)
        {
            // Bounded net within 600 states: exact verification of EVERY behavioural method.
            Assert.True(net.IsBounded(m0));

            uint maxOverall = 0;
            foreach (var p in places)
            {
                uint pBound = states.Max(m => m[p]!.Value);
                Assert.Equal(pBound, net.Bound(m0, p));
                if (pBound > maxOverall) maxOverall = pBound;
            }
            Assert.Equal(maxOverall, net.Bound(m0));
            Assert.True(net.IsKBounded(m0, maxOverall));
            if (maxOverall > 0)
                Assert.False(net.IsKBounded(m0, maxOverall - 1));
            Assert.Equal(maxOverall <= 1, net.IsSafe(m0));

            // ReachabilityGraph matches brute force.
            var rg = net.ReachabilityGraph(m0);
            Assert.Equal(states.Count, rg.MarkingCount);
            Assert.Equal(edges.Count, rg.EdgeCount);
            Assert.Equal(
                states.Select(m => Key(m, places)).OrderBy(x => x),
                rg.Markings.Select(m => Key(m, places)).OrderBy(x => x));

            // Deadlocks & IsDeadlockFree.
            var hasOutgoing = new bool[states.Count];
            foreach (var (u, _, _) in edges) hasOutgoing[u] = true;
            var expectedDeadlocks = Enumerable.Range(0, states.Count)
                .Where(i => !hasOutgoing[i])
                .Select(i => Key(states[i], places))
                .OrderBy(x => x)
                .ToArray();

            var actualDeadlocks = net.Deadlocks(m0).Select(m => Key(m, places)).OrderBy(x => x).ToArray();
            Assert.Equal(expectedDeadlocks, actualDeadlocks);
            Assert.Equal(expectedDeadlocks.Length == 0, net.IsDeadlockFree(m0));

            // Full reachability matrix for exact reversibility, home markings, and L0-L4 liveness.
            int n = states.Count;
            var reach = BruteForceReachabilityMatrix(n, edges);

            // Reversibility: initial state (0) reachable from every state u.
            bool expectedReversible = Enumerable.Range(0, n).All(u => reach[u, 0]);
            Assert.Equal(expectedReversible, net.IsReversible(m0));

            // Home markings: h reachable from every u.
            var expectedHome = Enumerable.Range(0, n)
                .Where(h => Enumerable.Range(0, n).All(u => reach[u, h]))
                .Select(h => Key(states[h], places))
                .OrderBy(x => x)
                .ToArray();

            var actualHome = net.HomeMarkings(m0).Select(m => Key(m, places)).OrderBy(x => x).ToArray();
            Assert.Equal(expectedHome, actualHome);
            Assert.True(net.TryHomeMarkings(m0, out var tryHome));
            Assert.Equal(expectedHome, tryHome!.Select(m => Key(m, places)).OrderBy(x => x).ToArray());

            // Mathematical identity: reversible <=> m0 is a home marking.
            Assert.Equal(expectedReversible, expectedHome.Contains(Key(states[0], places)));

            // Liveness L0-L4 by literal definition on finite graph.
            var levels = net.LivenessLevels(m0);
            Assert.Equal(transitions.Length, levels.Count);

            foreach (var t in transitions)
            {
                var tEdges = edges.Where(e => e.Tr == t).ToList();
                var enabledAt = tEdges.Select(e => e.Src).ToHashSet();

                LivenessLevel expectedLevel;
                if (tEdges.Count == 0)
                {
                    expectedLevel = LivenessLevel.L0Dead;
                }
                else if (Enumerable.Range(0, n).All(u => enabledAt.Any(v => reach[u, v])))
                {
                    expectedLevel = LivenessLevel.L4Live;
                }
                else if (tEdges.Any(e => reach[e.Dst, e.Src]))
                {
                    expectedLevel = LivenessLevel.L3;
                }
                else
                {
                    expectedLevel = LivenessLevel.L1;
                }

                Assert.Equal(expectedLevel, levels[t]);
                Assert.Equal(expectedLevel, net.Liveness(m0, t));
            }

            bool expectedLive = levels.Values.All(l => l == LivenessLevel.L4Live);
            Assert.Equal(expectedLive, net.IsLive(m0));
            if (expectedLive && transitions.Length > 0)
                Assert.True(net.IsDeadlockFree(m0));
        }
        else if (!net.IsBounded(m0))
        {
            // Confirmed unbounded net.
            Assert.Null(net.Bound(m0));
            Assert.False(net.IsSafe(m0));
            Assert.Null(net.IsReversible(m0));
            Assert.False(net.TryHomeMarkings(m0, out var hm));
            Assert.Null(hm);
            Assert.Throws<NotSupportedException>(() => net.HomeMarkings(m0));

            var firedInPrefix = edges.Select(e => e.Tr).ToHashSet();
            var levels = net.LivenessLevels(m0);
            foreach (var t in transitions)
            {
                if (firedInPrefix.Contains(t))
                    Assert.Equal(LivenessLevel.Unknown, levels[t]);
                else
                    Assert.True(levels[t] == LivenessLevel.L0Dead || levels[t] == LivenessLevel.Unknown);
            }

            if (levels.Values.Any(l => l == LivenessLevel.L0Dead))
                Assert.False(net.IsLive(m0));
            else
                Assert.Null(net.IsLive(m0));
        }
    }
}
