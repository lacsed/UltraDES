using System.Numerics;
using UltraDES.Bisimulation;
using UltraDES.Detectability;
using UltraDES.Diagnosability;
using UltraDES.Opacity;
using UltraDES.Optimization;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using Rational = UltraDES.Optimization.StructuralRational;

namespace UltraDES.Tests;

public class AlgorithmsFixesTests
{
    private static Event Visible(string name) => new(name, Controllability.Controllable);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RealDeadAndTauAreNotVerifierMarkers(bool returnOnDead)
    {
        var dead = new State("DEAD", Marking.Marked);
        var tau = Visible("Tau");
        var plant = new DFA(new Transition[] { (dead, tau, dead) }, dead, "ReservedNames");
        var relevant = new AbstractEvent[] { tau };
        Assert.True(plant.ObserverPropertyVerify(relevant, out var verifier, returnOnDead));
        var refined = plant.ObserverPropertySearch(relevant);
        foreach (var result in new[] { verifier, refined })
        {
            Assert.Equal(dead, result.InitialState);
            Assert.Contains(result.Transitions, t => t.Trigger == tau && t.Destination == dead);
            Assert.Contains(result.Transitions, t => t.Trigger != tau && t.Destination == dead);
        }
    }

    [Fact]
    public void HiddenRealTauExposesMarkingMismatchAndSearchUsesFreshName()
    {
        var marked = new State("DEAD", Marking.Marked);
        var other = new State("other");
        var tau = Visible("Tau");
        var taken = Visible("Tau'_1");
        var plant = new DFA(new Transition[] { (marked, tau, other), (other, taken, other) }, marked, "HiddenTau");
        var relevant = new AbstractEvent[] { taken };
        Assert.False(plant.ObserverPropertyVerify(relevant, out var verifier, returnOnDead: false));
        Assert.Contains(verifier.Transitions, t => t.Destination.IsMarked && t.Destination != marked
            && t.Destination.ToString() == "DEAD" && t.Trigger != tau);
        var result = plant.ObserverPropertySearch(relevant);
        Assert.Contains(result.Transitions, t => t.Trigger == Visible("Tau'_2") && t.Destination == other);
        Assert.Contains(plant.Transitions, t => t.Trigger == tau);
    }

    [Fact]
    public void VisibleTauCannotImpersonateMarkingLoop()
    {
        var a = new State("A", Marking.Marked);
        var b = new State("B");
        var tau = Visible("Tau");
        var hidden = Visible("hidden");
        var plant = new DFA(new Transition[] { (a, hidden, b), (b, tau, b) }, a, "VisibleTau");
        Assert.False(plant.ObserverPropertyVerify(new AbstractEvent[] { tau }, out _));
        var result = plant.ObserverPropertySearch(new AbstractEvent[] { tau });
        Assert.Contains(result.Transitions, t => t.Trigger == Visible("hidden'_1"));
    }

    [Fact]
    public void SwappingPairComponentsPreservesTheMergedSelfLoop()
    {
        var a = new State("A");
        var b = new State("B");
        var swap = Visible("swap");
        var plant = new DFA(new Transition[] { (b, Visible("u"), a), (a, swap, b), (b, swap, a) }, b, "Swap");
        var relevant = new AbstractEvent[] { swap };
        Assert.True(plant.ObserverPropertyVerify(relevant, out var verifier));
        var result = plant.ObserverPropertySearch(relevant);
        foreach (var graph in new[] { verifier, result })
        {
            var pair = Assert.Single(graph.States.OfType<CompoundState>());
            Assert.Contains(graph.Transitions, t => t.Trigger == swap && t.Origin == pair && t.Destination == pair);
        }
    }

    [Fact]
    public void SaturationBudgetIncludesBothSidesOfWeakMarkingMoves()
    {
        var edges = new[] { (0, -1, 1), (1, -1, 2), (2, 0, 2) };
        var marked = new[] { false, true, false };
        // Six epsilon moves, three observable moves and four omega moves from {0,1} to {1,2}.
        Assert.False(BisimulationAlgorithms.ObservationEquivalenceSaturationExceeds(3, edges, 9));
        Assert.True(BisimulationAlgorithms.SaturationExceedsWithMarking(3, edges, 12, marked));
        Assert.False(BisimulationAlgorithms.SaturationExceedsWithMarking(3, edges, 13, marked));
    }

    [Fact]
    public void MarkingAloneCanPushCompositionalPartitionOverBudget()
    {
        const int n = 1001;
        var cycle = Enumerable.Range(0, n).Select(i => (i, -1, (i + 1) % n)).ToArray();
        var marked = new bool[n];
        marked[0] = true;
        // Epsilon alone fits, but epsilon plus omega gives 2*n*n transitions. Strong bisimulation
        // distinguishes each distance to the marked vertex; weak bisimulation would merge them all.
        var partition = BisimulationAlgorithms.ComputeObservationEquivalencePartitionCore(n, 0, marked, cycle);
        Assert.Equal(n, partition.BlockCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeepTarjanUsesOneEdgePassAndHandlesChainsAndCycles(bool cycle)
    {
        const int count = 16001;
        var nodes = Enumerable.Range(0, count).Select(i => new State(i.ToString())).ToArray();
        var e = Visible("edge");
        int passes = 0;
        IEnumerable<(int, int)> Edges()
        {
            passes++;
            for (int i = 1; i < count; i++) yield return (i - 1, i);
            if (cycle) yield return (count - 1, 0);
        }

        var graph = Edges().StronglyConnectedComponents((x, y) => x == y);
        var transitions = Edges().Select(p => new Transition(nodes[p.Item1], e, nodes[p.Item2]));
        var observer = ObserverAlgorithms.TarjanSCC(transitions);
        Assert.Equal(2, passes);
        Assert.Equal(cycle ? 1 : count, graph.Count);
        Assert.Equal(graph.Count, observer.Count);
        Assert.Equal(cycle ? count : 1, graph[0].Count);
        Assert.Equal(graph[0].Count, observer[0].Count);
        Assert.Equal(count - 1, graph[0][0]);
        Assert.Equal(nodes[count - 1], observer[0][0]);
    }

    [Fact]
    public void SilentComponentsShareClosuresWithoutMergingOneWaySuccessors()
    {
        var closures = Graph.SilentClosures(new List<int>[] { new() { 1 }, new() { 0, 2 }, new() { 3 }, new() { 2 } });
        Assert.Same(closures[0], closures[1]);
        Assert.Same(closures[2], closures[3]);
        Assert.Equal(new[] { 0, 1, 2, 3 }, closures[0].OrderBy(x => x));
        Assert.Equal(new[] { 2, 3 }, closures[2].OrderBy(x => x));
    }

    private static (DFA Plant, HashSet<AbstractEvent> Hidden) SilentPlant()
    {
        var a = new State("A");
        var b = new State("B", Marking.Marked);
        var c = new State("C");
        var d = new State("D");
        var u = Visible("u");
        var v = Visible("v");
        var plant = new DFA(new Transition[]
        {
            (a, u, b), (b, u, a), (b, v, c), (b, Visible("x"), a),
            (c, Visible("y"), d), (d, Visible("y"), d)
        }, a, "Silent");
        return (plant, new HashSet<AbstractEvent> { u, v });
    }

    [Fact]
    public void DetectorRetainsLargeInitialEstimatePairsAndSingletonLoops()
    {
        var (plant, hidden) = SilentPlant();
        var detector = plant.CreateDetector(hidden);
        Assert.Equal("{A|B|C}", detector.InitialState.ToString());
        var targets = detector.Transitions.Where(t => t.Origin == detector.InitialState && t.Trigger == Visible("x"));
        Assert.Equal(new[] { "{A|B}", "{A|C}", "{B|C}" }, targets.Select(t => t.Destination.ToString()).OrderBy(x => x));
        Assert.Contains(detector.Transitions, t => t.Origin.ToString() == "{D}" && t.Destination == t.Origin);
        Assert.False(plant.IsStronglyDetectable(hidden));
        Assert.False(plant.IsStronglyPeriodicallyDetectable(hidden));
        Assert.True(plant.IsWeaklyDetectable(hidden));
        Assert.True(plant.IsWeaklyPeriodicallyDetectable(hidden));
    }

    [Fact]
    public void DetectorReusesInitialSingletonAndPairKeys()
    {
        var a = new State("a");
        var b = new State("b");
        var e = Visible("loop");
        var plant = new DFA(new Transition[] { (a, e, a), (b, e, b) }, a, "Loops");
        foreach (var seeds in new[] { new[] { a }, new[] { a, b } })
        {
            var detector = plant.CreateDetector(new HashSet<AbstractEvent>(), seeds);
            var loop = Assert.Single(detector.Transitions);
            Assert.Equal(detector.InitialState, loop.Destination);
        }
    }

    [Fact]
    public void OpacityRetainsInitialAndWindowHistoryAcrossSilentCycles()
    {
        var (plant, hidden) = SilentPlant();
        var a = new State("A");
        var b = new State("B", Marking.Marked);
        var d = new State("D");
        var secret = new HashSet<AbstractState> { a };
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(plant, hidden, secret, out var current));
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(plant, hidden, new HashSet<AbstractState> { d }, out _));
        Assert.Equal("(A), (B), (C)", current.InitialState.ToString());
        Assert.Contains(current.Transitions, t => t.Trigger == Visible("x") && t.Destination == current.InitialState);
        Assert.True(OpacityAlgorithms.InitialStateOpacity(plant, hidden, secret, new[] { a, b }, out _));
        Assert.False(OpacityAlgorithms.InitialFinalStateOpacity(plant, hidden,
            new HashSet<(AbstractState, AbstractState)> { (a, d) }, out _));
        Assert.True(OpacityAlgorithms.KStepsOpacity(plant, hidden, secret, 1, out var windows));
        var step = Assert.Single(windows.Transitions, t => t.Origin == windows.InitialState && t.Trigger == Visible("y"));
        Assert.Equal("(A,D), (B,D), (C,D)", step.Destination.ToString());
    }

    [Fact]
    public void DiagnosticObserverInternsMarkedSubsetsAndOmitsHiddenMoves()
    {
        var (plant, hidden) = SilentPlant();
        var observer = DiagnosticsAlgoritms.CreateObserver(plant, hidden);
        var initial = Assert.IsType<CompoundState>(observer.InitialState);
        Assert.True(initial.IsMarked);
        Assert.Equal("A|B|C", initial.ToString());
        Assert.DoesNotContain(observer.Transitions, t => hidden.Contains(t.Trigger));
        var loop = Assert.Single(observer.Transitions, t => t.Trigger == Visible("x"));
        Assert.Same(initial, loop.Destination);
        Assert.Contains(observer.Transitions, t => t.Trigger == Visible("y") && !t.Destination.IsMarked);
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(observer));
    }

    [Fact]
    public void RationalBitLengthUsesMagnitudeAndNormalizedDenominator()
    {
        Assert.Equal(1, default(Rational).MaxBitLength());
        Assert.Equal(1, Rational.Zero.MaxBitLength());
        Assert.Equal(1, Rational.MinusOne.MaxBitLength());
        Assert.Equal(8, new Rational(-128).MaxBitLength());
        var large = BigInteger.One << 4096;
        Assert.Equal(4097, new Rational(-large).MaxBitLength());
        Assert.Equal(4097, new Rational(3, large).MaxBitLength());
        Assert.Equal(4096, new Rational(large - 1).MaxBitLength());
        Assert.Equal(1, new Rational(large, -large).MaxBitLength());
    }

    [Fact]
    public void DualWarmStartHandlesInsertedSlackAndPreservesParentForSibling()
    {
        // Minimize x+y with 3x+2y=4 and y<=4. The optimum is (4/3,0).
        Rational[,] a = { { 3, 2, 0 }, { 0, 1, 1 } };
        Rational[] c = { 1, 1, 0 };
        var parent = StructuralSimplex.SolveMin(a, new Rational[] { 4, 4 }, c);
        Assert.Equal(StructuralLpStatus.Optimal, parent.Status);
        Assert.Equal(new Rational(4, 3), parent.ObjectiveValue);
        var basis = Assert.IsType<int[]>(parent.FinalBasis);
        var saved = basis.ToArray();

        // x<=1 inserts a slack before the old y slack, making the starting basis primal infeasible.
        Rational[,] left = { { 3, 2, 0, 0 }, { 1, 0, 1, 0 }, { 0, 1, 0, 1 } };
        Rational[] rhs = { 4, 1, 4 };
        Rational[] cost = { 1, 1, 0, 0 };
        var warm = StructuralSimplex.SolveMinWithBasis(left, rhs, cost, basis, insertedSlack: 2);
        var cold = StructuralSimplex.SolveMin(left, rhs, cost);
        Assert.Equal(StructuralLpStatus.Optimal, warm.Status);
        Assert.Equal(new Rational(3, 2), warm.ObjectiveValue);
        Assert.Equal(cold.Solution, warm.Solution);
        Assert.Equal(new Rational(1, 2), warm.Solution![1]);

        // The sibling x>=2 shifts the first RHS to -2, which proves infeasibility.
        var right = StructuralSimplex.SolveMinWithBasis(a, new Rational[] { -2, 4 }, c, basis);
        Assert.Equal(StructuralLpStatus.Infeasible, right.Status);
        Assert.Equal(saved, basis);
    }

    [Fact]
    public void WarmStartChecksDependentRowsAndFallsBackForInvalidBases()
    {
        Rational[,] a = { { 2, 1 }, { 4, 2 } };
        Rational[] b = { 3, 6 };
        Rational[] c = { 1, 1 };
        var expected = StructuralSimplex.SolveMin(a, b, c);
        Assert.Equal(new Rational(3, 2), expected.ObjectiveValue);
        foreach (var basis in new[] { new[] { 0 }, new[] { 1 }, new[] { 0, 0 }, Array.Empty<int>() })
        {
            var actual = StructuralSimplex.SolveMinWithBasis(a, b, c, basis);
            Assert.Equal(expected.Status, actual.Status);
            Assert.Equal(expected.ObjectiveValue, actual.ObjectiveValue);
            Assert.Equal(expected.Solution, actual.Solution);
        }
        var invalid = StructuralSimplex.SolveMinWithBasis(a, new Rational[] { 3, 7 }, c, new[] { 0 });
        Assert.Equal(StructuralLpStatus.Infeasible, invalid.Status);
    }

    [Fact]
    public void IntegerSearchBranchesAfterRootCutsAndRespectsNodeLimit()
    {
        // Nine independent 3x+2y=2 rows have fractional LP optima. At most eight rows can
        // receive cuts at the root. The only nonnegative integer solution has every (x,y)=(0,1).
        const int rows = 9;
        var a = new int[rows, 2 * rows];
        for (int i = 0; i < rows; i++)
        {
            a[i, 2 * i] = 3;
            a[i, 2 * i + 1] = 2;
        }
        var rhs = Enumerable.Repeat(2L, rows).ToArray();
        Assert.Equal(StructuralIlpStatus.NodeLimitExceeded,
            StructuralIlpSolver.SolveNonNegativeIntegerEquality(a, rhs, 1).Status);
        var result = StructuralIlpSolver.SolveNonNegativeIntegerEquality(a, rhs, 100);
        Assert.Equal(StructuralIlpStatus.Feasible, result.Status);
        var solution = Assert.IsType<BigInteger[]>(result.Solution);
        for (int i = 0; i < rows; i++)
        {
            Assert.Equal(BigInteger.Zero, solution[2 * i]);
            Assert.Equal(BigInteger.One, solution[2 * i + 1]);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(7, true)]
    [InlineData(13, true)]
    public void IntegerSearchMatchesNonnegativeFeasibility(int target, bool feasible)
    {
        int[,] a = { { 3, 2, 0 }, { 1, 0, -1 } };
        var result = StructuralIlpSolver.SolveNonNegativeIntegerEquality(a, new long[] { target, 0 }, 100);
        Assert.Equal(feasible ? StructuralIlpStatus.Feasible : StructuralIlpStatus.Infeasible, result.Status);
        if (!feasible) return;
        var x = Assert.IsType<BigInteger[]>(result.Solution);
        Assert.All(x, value => Assert.True(value.Sign >= 0));
        Assert.Equal(new BigInteger(target), 3 * x[0] + 2 * x[1]);
        Assert.Equal(x[0], x[2]);
    }
}
