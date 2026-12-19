#nullable enable
using UltraDES.PetriNets;
using UltraDES.PetriNets.Diagnosis;
using UltraDES.PetriNets.Stochastic;
using Xunit;
using M = UltraDES.PetriNets.Marking;
using T = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

public class PetriNetsFixesAndPerfTests
{
    [Fact]
    public void IncidenceAndFiringUseValueEqualityAndIgnoreZeroWeights()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new T("t");
        var net = new PetriNet(new[]
        {
            new Arc(p, t, 2), new Arc(new T("t"), q, 3), new Arc(q, t, 0)
        }, "weighted");
        Assert.Equal(p, Assert.Single(net.Inputs((Node)new T("t"))));
        Assert.Equal(q, Assert.Single(net.Outputs((Node)new T("t"))));
        Assert.Equal(t, Assert.Single(net.Outputs(new Place("p"))));
        Assert.Equal(t, Assert.Single(net.Inputs(new Place("q"))));
        Assert.Empty(net.Outputs(new Place("q")));
        Assert.Equal(3, net.Arcs.Count());

        var initial = M.Of((new Place("p"), 2));
        Assert.True(net.TryFire(initial, new T("t"), out var next));
        Assert.Equal(0u, next[p]);
        Assert.Equal(3u, next[q]);
        Assert.Equal(2u, initial[p]);
        Assert.False(net.IsEnabled(next, new T("t")));
        Assert.False(net.TryFire(next, new T("t"), out var disabled));
        Assert.Null(disabled);
        Assert.True(new ExtendedPetriNet(net).Fire(initial, new T("t")).Equals(next));
        var unknown = new T("missing");
        Assert.False(net.IsEnabled(initial, unknown));
        Assert.False(net.TryFire(initial, unknown, out var rejected));
        Assert.Null(rejected);
        Assert.Throws<InvalidOperationException>(() => net.Fire(initial, unknown));
    }

    [Fact]
    public void WideSelfLoopCopiesTheMarkingOnceAndPreservesOmega()
    {
        var places = Enumerable.Range(0, 256).Select(i => new Place($"p{i}")).ToArray();
        var t = new T("step");
        var net = new PetriNet(places.SelectMany(p => new[] { new Arc(p, t), new Arc(t, p, 2) }), "wide");
        var initial = new M(places.Select(p => (p, 1u))).Update(places[0], null);
        net.Fire(initial, t);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var after = net.Fire(initial, t);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        // A single dictionary fits comfortably; one copy per arc would take several MiB.
        Assert.InRange(bytes, 1L, 64L * 1024);
        Assert.Null(after[places[0]]);
        Assert.All(places.Skip(1), p => Assert.Equal(2u, after[p]));
        Assert.Equal(1u, initial[places[1]]);
    }

    [Fact]
    public void MarkingsIgnoreOnlyMissingZerosWithoutAllocatingDuringComparison()
    {
        var p = new Place("p");
        var q = new Place("q");
        var r = new Place("r");
        var a = M.Of((p, 3), (q, 0));
        var b = M.Of((r, 0), (new Place("p"), 3));
        Assert.True(a.Equals(b) && b.Equals(a));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Contains(b, new HashSet<M> { a });
        Assert.False(a.Equals(b.Update(p, 4)));
        Assert.False(a.Equals(b.Update(r, 1)));
        Assert.False(b.Update(r, null).Equals(a));
        Assert.False(a.Equals(b.Update(r, null)));
        Assert.True(a.Update(p, null).Equals(b.Update(p, null)));
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool equal = true;
        for (int i = 0; i < 100; i++) equal &= a.Equals(b);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(equal);
        Assert.Equal(0L, allocated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedLabelPrunesDominatedExplanationsOnlyAtTheSameMarking(bool distinct)
    {
        var start = new Place("start");
        var hidden = new Place("hidden");
        var left = new Place("left");
        var right = distinct ? new Place("right") : left;
        var direct = new T("direct");
        var fault = new T("fault");
        var indirect = new T("indirect");
        var finish = new T("finish");
        var net = new PetriNet(new[]
        {
            new Arc(start, direct), new Arc(direct, left), new Arc(start, fault), new Arc(fault, hidden),
            new Arc(hidden, indirect), new Arc(indirect, right), new Arc(right, finish)
        }, "shared");
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var labeled = new LabeledPetriNet(net, new Dictionary<T, AbstractEvent>
        {
            [direct] = a, [indirect] = a, [finish] = b
        }, M.Of((start, 1)));
        var diagnoser = new BasisMarkingDiagnoser(labeled,
            new Dictionary<string, IReadOnlyCollection<T>> { ["F"] = new[] { fault } });
        var observer = diagnoser.CreateObserver();
        var frontier = observer.Observe(a);
        Assert.Equal(distinct ? 2 : 1, frontier.Count);
        if (distinct) Assert.Contains(frontier, s => s.Marking[right] == 1 && s.Justification[fault] == 1);
        var word = new AbstractEvent[] { a, b };
        var expected = distinct ? DiagnosisState.FaultCertain : DiagnosisState.NoFault;
        Assert.Single(observer.Observe(b));
        Assert.Equal(expected, observer.Diagnose()["F"]);
        Assert.Equal(expected, diagnoser.Diagnose(word)["F"]);
        Assert.Equal(expected, diagnoser.BuildBasisReachabilityGraph().Diagnose(word)["F"]);
        Assert.Equal(distinct, Assert.Single(diagnoser.ConsistentBasisMarkings(word)).Justification.ContainsKey(fault));
    }

    [Fact]
    public void S3prRejectsResourceSelfLoopBetweenOperations()
    {
        var idle = new Place("idle");
        var a = new Place("a");
        var b = new Place("b");
        var r = new Place("tool");
        var enter = new T("enter");
        var swap = new T("swap");
        var leave = new T("leave");
        var net = new PetriNet(new (Node, Node)[]
        {
            (idle, enter), (r, enter), (enter, a), (a, swap), (r, swap), (swap, r), (swap, b),
            (b, leave), (leave, r), (leave, idle)
        }, "self-loop");
        var error = Assert.Throws<ArgumentException>(() => new S3prNet(net, new[] { idle }, new[] { a, b },
            new[] { r }, M.Of((idle, 1), (r, 1))));
        Assert.Contains("swap", error.Message);
        Assert.Contains("acquire and release", error.Message);
        Assert.Contains("tool", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyPositiveProbabilityPathsCanReachATimelessTrap(bool tied)
    {
        var home = new Place("home");
        var choice = new Place("choice");
        var trap = new Place("trap");
        var start = new T("start");
        var high = new T("high");
        var low = new T("low");
        var loop = new T("loop");
        var net = new PetriNet(new (Node, Node)[]
        {
            (home, start), (start, choice), (choice, high), (high, home),
            (choice, low), (low, trap), (trap, loop), (loop, trap)
        }, "priority");
        var gspn = new GeneralizedStochasticPetriNet(net).WithTimedTransition(start, 2)
            .WithImmediateTransition(high, priority: 2).WithImmediateTransition(low, priority: tied ? 2 : 1)
            .WithImmediateTransition(loop);
        var initial = M.Of((choice, 1));
        if (tied)
        {
            Assert.Contains("Timeless trap", Assert.Throws<InvalidOperationException>(() => gspn.Solve(initial)).Message);
            return;
        }
        var solution = gspn.Solve(initial);
        Assert.Equal(1.0, solution.Probability(M.Of((home, 1))));
        Assert.Equal(2.0, solution.Throughput(high));
        Assert.Equal(0.0, solution.Throughput(low));
        Assert.Equal(0.0, solution.Throughput(loop));
    }

    [Fact]
    public void SuppressedTangibleBranchCannotActivateADownstreamTrap()
    {
        var start = new Place("start");
        var done = new Place("done");
        var suppressed = new Place("suppressed");
        var trap = new Place("trap");
        var win = new T("win");
        var lose = new T("lose");
        var enter = new T("enter");
        var loop = new T("loop");
        var net = new PetriNet(new (Node, Node)[]
        {
            (start, win), (win, done), (start, lose), (lose, suppressed),
            (suppressed, enter), (enter, trap), (trap, loop), (loop, trap)
        }, "downstream");
        var solution = new GeneralizedStochasticPetriNet(net).WithImmediateTransition(win, priority: 2)
            .WithImmediateTransition(lose).WithTimedTransition(enter, 1).WithImmediateTransition(loop)
            .Solve(M.Of((start, 1)));
        Assert.Equal(1.0, solution.Probability(M.Of((done, 1))));
        Assert.True(solution.Chain.TryGetStateIndex(M.Of((suppressed, 1)), out _));
        Assert.Equal(0.0, solution.Throughput(enter));
        Assert.Equal(0.0, solution.Throughput(loop));
    }

    [Fact]
    public void TransientCycleSplitsFlowBetweenAbsorbingClasses()
    {
        var p = new Place("p");
        var q = new Place("q");
        var a = new Place("a");
        var b = new Place("b");
        var forward = new T("forward");
        var back = new T("back");
        var first = new T("first");
        var second = new T("second");
        var net = new PetriNet(new (Node, Node)[]
        {
            (p, forward), (forward, q), (q, back), (back, p), (p, first), (first, a), (q, second), (second, b)
        }, "transient");
        var solution = new GeneralizedStochasticPetriNet(net).WithTimedTransition(forward, 3)
            .WithTimedTransition(back, 2).WithTimedTransition(first, 1).WithTimedTransition(second, 2)
            .Solve(M.Of((p, 1)), options: new GspnSolverOptions { Method = GspnSolverMethod.Iterative });
        Assert.Equal(0.4, solution.Probability(M.Of((a, 1))), 12);
        Assert.Equal(0.6, solution.Probability(M.Of((b, 1))), 12);
        Assert.Equal(0.0, solution.Probability(M.Of((p, 1))));
    }

    [Fact]
    public void VanishingComponentsRouteRepeatedVisitsToMultipleAbsorbingClasses()
    {
        var p = new Place("p");
        var q = new Place("q");
        var r = new Place("r");
        var a = new Place("a");
        var b = new Place("b");
        var forward = new T("forward");
        var back = new T("back");
        var onward = new T("onward");
        var first = new T("first");
        var second = new T("second");
        var net = new PetriNet(new (Node, Node)[]
        {
            (p, forward), (forward, q), (q, back), (back, p), (q, onward), (onward, r),
            (p, first), (first, a), (r, second), (second, b)
        }, "absorption");
        var solution = new GeneralizedStochasticPetriNet(net).WithImmediateTransition(forward)
            .WithImmediateTransition(back).WithImmediateTransition(onward).WithImmediateTransition(first)
            .WithImmediateTransition(second).Solve(M.Of((p, 1)));
        Assert.Equal(2.0 / 3, solution.Probability(M.Of((a, 1))), 12);
        Assert.Equal(1.0 / 3, solution.Probability(M.Of((b, 1))), 12);
    }

    [Fact]
    public void IterativeSolverChecksSlowCutEvenWhenFirstStepIsBelowTolerance()
    {
        var p = Enumerable.Range(0, 4).Select(i => new Place($"p{i}")).ToArray();
        var t = Enumerable.Range(0, 6).Select(i => new T($"t{i}")).ToArray();
        var arcs = new List<Arc>();
        for (int i = 0; i < 3; i++)
        {
            arcs.Add(new Arc(p[i], t[2 * i]));
            arcs.Add(new Arc(t[2 * i], p[i + 1]));
            arcs.Add(new Arc(p[i + 1], t[2 * i + 1]));
            arcs.Add(new Arc(t[2 * i + 1], p[i]));
        }
        var gspn = new GeneralizedStochasticPetriNet(new PetriNet(arcs, "slow bridge"));
        double[] rates = { 1, 1, 1e-14, 3e-14, 1, 1 };
        for (int i = 0; i < t.Length; i++) gspn.WithTimedTransition(t[i], rates[i]);
        var initial = M.Of((p[0], 1));
        var options = new GspnSolverOptions { Method = GspnSolverMethod.Iterative, MaxIterations = 1 };
        Assert.Throws<InvalidOperationException>(() => gspn.Solve(initial, options: options));
        options.MaxIterations = 1000;
        var solution = gspn.Solve(initial, options: options);
        for (int i = 0; i < p.Length; i++)
            Assert.Equal(i < 2 ? 0.375 : 0.125, solution.Probability(M.Of((p[i], 1))), 10);
    }

    [Fact]
    public void SparseBirthDeathChainAllocatesDenseGeneratorOnlyOnRequest()
    {
        var full = new Place("full");
        var free = new Place("free");
        var add = new T("add");
        var remove = new T("remove");
        var net = new PetriNet(new (Node, Node)[]
        {
            (free, add), (add, full), (full, remove), (remove, free)
        }, "queue");
        var gspn = new GeneralizedStochasticPetriNet(net).WithTimedTransition(add, 1).WithTimedTransition(remove, 1);
        var options = new GspnSolverOptions { Method = GspnSolverMethod.Iterative };
        const int n = 2048;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var solution = gspn.Solve(M.Of((free, n - 1)), options: options);
        var chain = solution.Chain;
        double rate = chain.Rate(0, 1);
        double exit = chain.ExitRate(1);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < (long)n * n * sizeof(double), $"Allocated {allocated} bytes before Generator access.");
        Assert.Equal(n, chain.StateCount);
        Assert.Equal(1.0 / n, solution.Probability(solution.InitialMarking), 12);
        Assert.Equal(1.0, rate);
        Assert.Equal(2.0, exit);
        var dense = chain.Generator;
        Assert.Equal(-2.0, dense[1, 1]);
        Assert.Equal(0.0, dense[0, n - 1]);
        dense[0, 1] = 99;
        Assert.Equal(1.0, chain.Rate(0, 1));
    }

    [Fact]
    public void LongVanishingPathIsSparseAndCountsEveryImmediateFiring()
    {
        const int length = 2048;
        var free = new Place("free");
        var full = new Place("full");
        var step = new T("step");
        var reset = new T("reset");
        var net = new PetriNet(new[]
        {
            new Arc(free, step), new Arc(step, full), new Arc(full, reset, length), new Arc(reset, free, length)
        }, "long path");
        var gspn = new GeneralizedStochasticPetriNet(net).WithImmediateTransition(step).WithTimedTransition(reset, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var solution = gspn.Solve(M.Of((free, length)));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < (long)length * length * sizeof(double), $"Allocated {allocated} bytes.");
        Assert.Single(solution.TangibleMarkings);
        Assert.Equal(length, solution.VanishingMarkings.Count);
        Assert.Equal(2.0 * length, solution.Throughput(step));
    }

    [Fact]
    public void WeightedSplitJoinFindsBothMinimalSupportsAcrossBitsetWords()
    {
        var root = new Place("a");
        var left = new Place("y");
        var right = new Place("z");
        var split = new T("split");
        var join = new T("join");
        var arcs = new List<Arc>
        {
            new(root, split), new(split, left, 2), new(split, right),
            new(left, join, 2), new(right, join), new(join, root)
        };
        // Singleton self-loops separate the split and join places in the sorted index.
        for (int i = 0; i < 65; i++)
        {
            var p = new Place($"p{i}");
            var t = new T($"t{i}");
            arcs.Add(new Arc(p, t));
            arcs.Add(new Arc(t, p));
        }
        var net = new PetriNet(arcs, "split and join");
        var invariants = net.PlaceInvariants();
        Assert.Equal(67, invariants.Count);
        Assert.Contains(invariants, v => v.Support.Count == 2 && v[root] == 2 && v[left] == 1);
        Assert.Contains(invariants, v => v.Support.Count == 2 && v[root] == 1 && v[right] == 1);
        var cycle = Assert.Single(net.TransitionInvariants(), v => v.Support.Count > 1);
        Assert.Equal(1, cycle[split]);
        Assert.Equal(1, cycle[join]);
        foreach (var sets in new[] { net.MinimalSiphons(), net.MinimalTraps() })
        {
            Assert.Equal(67, sets.Count);
            Assert.Contains(sets, s => s.Count == 2 && s.Contains(root) && s.Contains(left));
            Assert.Contains(sets, s => s.Count == 2 && s.Contains(root) && s.Contains(right));
        }
        Assert.Throws<InvalidOperationException>(() => net.MinimalSiphons(66));
    }
}
