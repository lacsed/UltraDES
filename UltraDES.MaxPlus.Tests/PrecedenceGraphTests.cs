using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class PrecedenceGraphTests
{
    [Fact]
    public void Of_FollowsBaccelliConvention_ArcJToIForAij()
    {
        // A[0, 1] = 7 => arc 1 -> 0 with weight 7
        // A[1, 0] = 2 => arc 0 -> 1 with weight 2
        // A[2, 1] = 5 => arc 1 -> 2 with weight 5
        var a = MaxPlusMatrix.Parse("[ε 7 ε; 2 ε ε; ε 5 ε]");

        var g = PrecedenceGraph.Of(a);

        Assert.Equal(3, g.NodeCount);
        Assert.Equal(3, g.Arcs.Count);
        Assert.Contains((From: 1, To: 0, Weight: 7.0), g.Arcs);
        Assert.Contains((From: 0, To: 1, Weight: 2.0), g.Arcs);
        Assert.Contains((From: 1, To: 2, Weight: 5.0), g.Arcs);
        Assert.DoesNotContain((From: 2, To: 1, Weight: 5.0), g.Arcs);
    }

    [Fact]
    public void EmptyAndSingleNodeGraphs_StronglyConnectedConvention()
    {
        var empty = MaxPlusMatrix.Zero(0, 0);
        var gEmpty = PrecedenceGraph.Of(empty);
        Assert.Equal(0, gEmpty.NodeCount);
        Assert.Empty(gEmpty.Arcs);
        Assert.Empty(gEmpty.StronglyConnectedComponents());
        Assert.False(gEmpty.IsStronglyConnected);
        Assert.False(Spectral.IsIrreducible(empty));

        var singleEps = MaxPlusMatrix.Parse("[ε]");
        var gEps = PrecedenceGraph.Of(singleEps);
        Assert.Equal(1, gEps.NodeCount);
        Assert.Empty(gEps.Arcs);
        Assert.Single(gEps.StronglyConnectedComponents());
        Assert.Equal([0], gEps.StronglyConnectedComponents()[0]);
        Assert.False(gEps.IsStronglyConnected);
        Assert.False(Spectral.IsIrreducible(singleEps));

        var singleLoop = MaxPlusMatrix.Parse("[3.5]");
        var gLoop = PrecedenceGraph.Of(singleLoop);
        Assert.Equal(1, gLoop.NodeCount);
        Assert.Single(gLoop.Arcs);
        Assert.Equal((0, 0, 3.5), gLoop.Arcs[0]);
        Assert.Single(gLoop.StronglyConnectedComponents());
        Assert.True(gLoop.IsStronglyConnected);
        Assert.True(Spectral.IsIrreducible(singleLoop));
    }

    [Fact]
    public void StronglyConnectedComponents_SingleCycleAndDag()
    {
        // Cycle 0 -> 1 -> 2 -> 0: A[1,0]=1, A[2,1]=2, A[0,2]=3
        var cycle = MaxPlusMatrix.Parse("[ε ε 3; 1 ε ε; ε 2 ε]");
        var gCycle = PrecedenceGraph.Of(cycle);
        var cycleSccs = gCycle.StronglyConnectedComponents();
        Assert.Single(cycleSccs);
        Assert.Equal([0, 1, 2], cycleSccs[0]);
        Assert.True(gCycle.IsStronglyConnected);

        // Strictly lower triangular: A[1,0]=1, A[2,1]=2 => DAG 0 -> 1 -> 2
        var dag = MaxPlusMatrix.Parse("[ε ε ε; 1 ε ε; ε 2 ε]");
        var gDag = PrecedenceGraph.Of(dag);
        var dagSccs = gDag.StronglyConnectedComponents();
        Assert.Equal(3, dagSccs.Count);
        Assert.False(gDag.IsStronglyConnected);

        // Tarjan reverse topological order: for arc u -> v, SCC(v) comes before SCC(u).
        var pos = new int[3];
        for (var c = 0; c < dagSccs.Count; c++)
        {
            Assert.Single(dagSccs[c]);
            pos[dagSccs[c][0]] = c;
        }
        Assert.True(pos[2] < pos[1]);
        Assert.True(pos[1] < pos[0]);
    }

    [Fact]
    public void StronglyConnectedComponents_MultiComponentGraph()
    {
        // Three SCCs:
        // C0 = {0, 1} (0 <-> 1)
        // C1 = {2} (singleton, no self-loop)
        // C2 = {3, 4, 5} (3 -> 4 -> 5 -> 3)
        // Cross arcs: 1 -> 2, 2 -> 3, 0 -> 5 (all from earlier to later component).
        var arcs = new (int From, int To, double Weight)[]
        {
            (0, 1, 1.0), (1, 0, 2.0),
            (3, 4, 1.0), (4, 5, 1.0), (5, 3, 1.0),
            (1, 2, 0.0), (2, 3, 0.0), (0, 5, 0.0)
        };
        var g = new PrecedenceGraph(6, arcs);

        Assert.False(g.IsStronglyConnected);
        var sccs = g.StronglyConnectedComponents();
        Assert.Equal(3, sccs.Count);

        var compOf = new int[6];
        for (var c = 0; c < sccs.Count; c++)
        {
            foreach (var v in sccs[c])
                compOf[v] = c;
        }

        Assert.Equal(compOf[0], compOf[1]);
        Assert.Equal(compOf[3], compOf[4]);
        Assert.Equal(compOf[4], compOf[5]);
        Assert.NotEqual(compOf[0], compOf[2]);
        Assert.NotEqual(compOf[2], compOf[3]);
        Assert.NotEqual(compOf[0], compOf[3]);

        // Reverse topological order: C2 precedes C1 precedes C0.
        Assert.True(compOf[3] < compOf[2]);
        Assert.True(compOf[2] < compOf[0]);
    }

    [Fact]
    public void StronglyConnectedComponents_LargeGraph_IterativeTarjanNoStackOverflow()
    {
        const int n = 5_000;
        var arcs = new (int From, int To, double Weight)[n];
        for (var i = 0; i < n; i++)
            arcs[i] = (i, (i + 1) % n, 1.0);

        var g = new PrecedenceGraph(n, arcs);
        Assert.True(g.IsStronglyConnected);
        var sccs = g.StronglyConnectedComponents();
        Assert.Single(sccs);
        Assert.Equal(n, sccs[0].Count);
    }

    [Fact]
    public void Validation_RejectsInvalidMatricesAndGraphs()
    {
        Assert.Throws<ArgumentNullException>(() => PrecedenceGraph.Of(null!));
        Assert.Throws<ArgumentException>(() => PrecedenceGraph.Of(MaxPlusMatrix.Zero(2, 3)));

        var withTop = MaxPlusMatrix.Parse("[1 ⊤; 2 3]");
        Assert.Throws<ArgumentException>(() => PrecedenceGraph.Of(withTop));

        var negNodes = new PrecedenceGraph(-1, Array.Empty<(int, int, double)>());
        Assert.Throws<ArgumentOutOfRangeException>(() => negNodes.StronglyConnectedComponents());

        var nullArcs = new PrecedenceGraph(2, null!);
        Assert.Throws<ArgumentNullException>(() => nullArcs.StronglyConnectedComponents());

        var badArc = new PrecedenceGraph(2, [(0, 2, 1.0)]);
        Assert.Throws<ArgumentOutOfRangeException>(() => badArc.StronglyConnectedComponents());
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = badArc.IsStronglyConnected);
    }
}
