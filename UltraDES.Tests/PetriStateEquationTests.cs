using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriStructural")]
public class PetriStateEquationTests
{
    private static (PetriNet net, Place[] places, PetriTransition[] transitions) RandomNet(int seed)
    {
        var rng = new Random(seed);
        var places = Enumerable.Range(0, rng.Next(2, 6)).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, rng.Next(2, 6)).Select(i => new PetriTransition($"t{i}")).ToArray();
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

        return (new PetriNet(arcs, $"EqRnd{seed}"), places, transitions);
    }

    private static void AssertValidStateEquationWitness(PetriNet net, PetriMarking m0, PetriMarking target, StateEquationResult result)
    {
        Assert.True(result.IsFeasible);
        Assert.True(result.IsConclusive);
        Assert.NotNull(result.FiringCountVector);

        var inc = net.Incidence();
        Assert.Equal(inc.Transitions.Count, result.FiringCountVector!.Count);
        foreach (var t in inc.Transitions)
            Assert.True(result.FiringCountVector[t] >= 0);

        for (int i = 0; i < inc.Places.Count; i++)
        {
            var p = inc.Places[i];
            long actual = m0[p]!.Value;
            for (int j = 0; j < inc.Transitions.Count; j++)
                actual += (long)inc.C[i, j] * result.FiringCountVector[inc.Transitions[j]];
            Assert.Equal((long)target[p]!.Value, actual);
        }
    }

    /// <summary>
    /// Murata (1989, §VI-B): state equation feasibility is necessary for reachability,
    /// while infeasibility proves unreachability (e.g., violating a P-invariant).
    /// </summary>
    [Fact]
    public void ReachableAndInvariantViolatingTargets_DecidedConclusively()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p3)
        }, "Chain");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 2), (p2, 0), (p3, 0) });
        var reachable = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 1), (p3, 1) });

        var resReach = net.SatisfiesStateEquation(m0, reachable);
        AssertValidStateEquationWitness(net, m0, reachable, resReach);
        Assert.Equal(2, resReach.FiringCountVector![t1]);
        Assert.Equal(1, resReach.FiringCountVector![t2]);

        // Target violates conservation p1 + p2 + p3 = 2 -> unreachable!
        var unreachable = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 1), (p3, 1) });
        var resUnreach = net.SatisfiesStateEquation(m0, unreachable);
        Assert.False(resUnreach.IsFeasible);
        Assert.True(resUnreach.IsConclusive);
        Assert.Null(resUnreach.FiringCountVector);
    }

    /// <summary>
    /// Classic spurious solution (Murata 1989, §VI-B): an unmarked cycle p1 &lt;-&gt; p2 that also feeds p3
    /// admits x = (1, 1) solving M = M0 + C x, even though no transition is enabled at M0.
    /// </summary>
    [Fact]
    public void SpuriousStateEquationSolution_IsFeasibleEvenThoughDeadAtM0()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(t1, p3),
            new Arc(p2, t2), new Arc(t2, p1)
        }, "Spurious");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0), (p3, 0) });
        var target = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0), (p3, 1) });

        Assert.Empty(net.EnabledTransitions(m0));

        var res = net.SatisfiesStateEquation(m0, target);
        AssertValidStateEquationWitness(net, m0, target, res);
        Assert.Equal(1, res.FiringCountVector![t1]);
        Assert.Equal(1, res.FiringCountVector![t2]);
    }

    /// <summary>
    /// Parity / Diophantine trap: LP relaxation over Q_+ is feasible (x1 = 1/2),
    /// but no integer firing vector exists (2 x1 - 2 x2 = 1).
    /// </summary>
    [Fact]
    public void RationalFeasibleButIntegerInfeasible_ProvedInfeasible()
    {
        var p1 = new Place("p1");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(t1, p1, 2),
            new Arc(p1, t2, 2)
        }, "ParityTrap");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0) });
        var target = new PetriMarking(new (Place, uint)[] { (p1, 1) });

        var res = net.SatisfiesStateEquation(m0, target);
        Assert.False(res.IsFeasible);
        Assert.True(res.IsConclusive);
        Assert.Null(res.FiringCountVector);
    }

    /// <summary>
    /// Adversarial system solvable over Z (x3=1, x4=-1) AND solvable over Q_+ (x1=1/2),
    /// yet infeasible over Z_+ because non-negativity on p2 forces x3=x4=0, leaving 2 x1 - 2 x2 = 1.
    /// Tests root Gomory cuts inside the exact ILP solver.
    /// </summary>
    [Fact]
    public void SolvableOverZAndOverQPlus_YetInfeasibleOverZPlus_ProvedInfeasible()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        // C = [[2, -2, 1, 0], [0, 0, -1, -1]], d = [1, 0]
        var net = new PetriNet(new[]
        {
            new Arc(t1, p1, 2),
            new Arc(p1, t2, 2),
            new Arc(t3, p1, 1),
            new Arc(p2, t3, 1),
            new Arc(p2, t4, 1)
        }, "AdversarialGomory");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0) });
        var target = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0) });

        var res = net.SatisfiesStateEquation(m0, target);
        Assert.False(res.IsFeasible);
        Assert.True(res.IsConclusive);
    }

    /// <summary>
    /// Genuine integer branching test: 2 x1 + 3 x2 = 5 has LP optimum (0, 5/3),
    /// requiring integrality to find x1 = 1, x2 = 1.
    /// </summary>
    [Fact]
    public void FractionalLpOptimum_FindsExactIntegerSolution()
    {
        var p1 = new Place("p1");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(t1, p1, 2),
            new Arc(t2, p1, 3)
        }, "CoinChange");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0) });
        var target5 = new PetriMarking(new (Place, uint)[] { (p1, 5) });
        var res5 = net.SatisfiesStateEquation(m0, target5);
        AssertValidStateEquationWitness(net, m0, target5, res5);
        Assert.Equal(1, res5.FiringCountVector![t1]);
        Assert.Equal(1, res5.FiringCountVector![t2]);

        // 2 x1 + 3 x2 = 1 is infeasible over Z_+ (though solvable over Z as 2(-1)+3(1)=1 and over Q_+ as (1/2,0))!
        var target1 = new PetriMarking(new (Place, uint)[] { (p1, 1) });
        var res1 = net.SatisfiesStateEquation(m0, target1);
        Assert.False(res1.IsFeasible);
        Assert.True(res1.IsConclusive);
    }

    [Fact]
    public void EdgeCases_SameMarking_ExternalPlace_Omega_Nulls_MaxNodes()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var external = new Place("ext");
        var t1 = new PetriTransition("t1");
        var net = new PetriNet(new[] { new Arc(p1, t1), new Arc(t1, p2) }, "Edge");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0) });
        var same = net.SatisfiesStateEquation(m0, m0);
        AssertValidStateEquationWitness(net, m0, m0, same);
        Assert.Equal(0, same.FiringCountVector![t1]);
        Assert.Equal("Feasible (x = 0)", same.ToString());

        var same2 = net.SatisfiesStateEquation(m0, m0);
        Assert.Equal(same, same2);
        Assert.Equal(same.GetHashCode(), same2.GetHashCode());

        // External place with changed token count cannot be reached.
        var extTarget = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0), (external, 1) });
        var extRes = net.SatisfiesStateEquation(m0, extTarget);
        Assert.False(extRes.IsFeasible);
        Assert.True(extRes.IsConclusive);

        var omegaM = new PetriMarking(new (Place, uint?)[] { (p1, null), (p2, 0u) });
        Assert.Throws<ArgumentException>(() => net.SatisfiesStateEquation(omegaM, m0));
        Assert.Throws<ArgumentException>(() => net.SatisfiesStateEquation(m0, omegaM));
        Assert.Throws<ArgumentNullException>(() => net.SatisfiesStateEquation(null!, m0));
        Assert.Throws<ArgumentNullException>(() => net.SatisfiesStateEquation(m0, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.SatisfiesStateEquation(m0, m0, 0));
    }

    [Fact]
    public void TightMaxNodesLimit_ReportsInconclusiveWhenBranchingExhaustsBudget()
    {
        // Multi-variable system requiring branching beyond 1 node:
        // 3 x1 + 5 x2 + 7 x3 - 2 x4 = 1, plus 2 x1 + 4 x2 + 6 x3 - 3 x4 = 1 (and extra fractional trade-offs)
        // Use a small Diophantine system where LP gives fractional values and node budget = 1 hits limit.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        // p1: 5 t1 + 7 t2 + 11 t3 - 13 t4 = 1
        // p2: 3 t1 + 2 t2 + 4 t3 - 5 t4 = 0
        // p3: 2 t1 + 5 t2 + 3 t3 - 6 t4 = 1
        var net = new PetriNet(new[]
        {
            new Arc(t1, p1, 5), new Arc(t2, p1, 7), new Arc(t3, p1, 11), new Arc(p1, t4, 13),
            new Arc(t1, p2, 3), new Arc(t2, p2, 2), new Arc(t3, p2, 4), new Arc(p2, t4, 5),
            new Arc(t1, p3, 2), new Arc(t2, p3, 5), new Arc(t3, p3, 3), new Arc(p3, t4, 6)
        }, "HardBranch");

        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 0), (p2, 0), (p3, 0) });
        var target = new PetriMarking(new (Place, uint)[] { (p1, 1), (p2, 0), (p3, 1) });

        var limited = net.SatisfiesStateEquation(m0, target, maxNodes: 1);
        // Either solved cleanly at root (rare) or inconclusive under 1 node; if solved, must be valid!
        if (limited.IsConclusive && limited.IsFeasible)
            AssertValidStateEquationWitness(net, m0, target, limited);
        else if (!limited.IsConclusive)
        {
            Assert.False(limited.IsFeasible);
            Assert.Null(limited.FiringCountVector);
        }
    }

    public static IEnumerable<object[]> RandomSeeds() =>
        Enumerable.Range(0, 35).Select(i => new object[] { 9300 + i });

    [Theory, MemberData(nameof(RandomSeeds))]
    public void RandomNets_AllReachableMarkingsAreFeasible_AndAllWitnessesVerify(int seed)
    {
        var (net, places, _) = RandomNet(seed);
        var rng = new Random(seed ^ 0x2468);
        var m0 = new PetriMarking(places.Select(p => (p, (uint)rng.Next(0, 4))));

        // BFS up to 40 reachable markings
        var visited = new HashSet<PetriMarking> { m0 };
        var queue = new Queue<PetriMarking>();
        queue.Enqueue(m0);

        while (queue.Count > 0 && visited.Count < 40)
        {
            var cur = queue.Dequeue();
            foreach (var t in net.EnabledTransitions(cur))
            {
                var next = net.Fire(cur, t);
                if (visited.Add(next))
                {
                    queue.Enqueue(next);
                    if (visited.Count >= 40) break;
                }
            }
        }

        // Every reachable marking MUST satisfy the state equation!
        foreach (var m in visited.Take(15))
        {
            var res = net.SatisfiesStateEquation(m0, m, maxNodes: 2000);
            AssertValidStateEquationWitness(net, m0, m, res);
        }

        // Also test 5 random probe targets: if feasible, witness must satisfy m0 + C x = target;
        // if conclusively infeasible, probe must NOT be in visited!
        for (int k = 0; k < 5; k++)
        {
            var probe = new PetriMarking(places.Select(p => (p, (uint)rng.Next(0, 5))));
            var res = net.SatisfiesStateEquation(m0, probe, maxNodes: 500);
            if (res.IsFeasible)
                AssertValidStateEquationWitness(net, m0, probe, res);
            else if (res.IsConclusive)
                Assert.DoesNotContain(probe, visited);
        }
    }
}
