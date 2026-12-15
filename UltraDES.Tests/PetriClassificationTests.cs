using UltraDES.PetriNets;
using Xunit;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriStructural")]
public class PetriClassificationTests
{
    /// <summary>
    /// Simple cycle p1 -> t1 -> p2 -> t2 -> p1 belongs to every structural subclass
    /// (StateMachine, MarkedGraph, FreeChoice, ExtendedFreeChoice, AsymmetricChoice, Ordinary, Pure,
    /// Conservative, Consistent).
    /// </summary>
    [Fact]
    public void SimpleCycle_HasAllStructuralClasses()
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

        Assert.True(net.IsOrdinary());
        Assert.True(net.IsPure());
        Assert.True(net.IsStateMachine());
        Assert.True(net.IsMarkedGraph());
        Assert.True(net.IsFreeChoice());
        Assert.True(net.IsExtendedFreeChoice());
        Assert.True(net.IsAsymmetricChoice());

        var expected = NetClass.Ordinary | NetClass.Pure | NetClass.StateMachine | NetClass.MarkedGraph |
                       NetClass.FreeChoice | NetClass.ExtendedFreeChoice | NetClass.AsymmetricChoice |
                       NetClass.Conservative | NetClass.Consistent;
        Assert.Equal(expected, net.Classify());
    }

    /// <summary>
    /// Murata (1989, §IV-A): State Machine with branching choice (not a Marked Graph).
    /// </summary>
    [Fact]
    public void BranchingStateMachine_NotMarkedGraph_IsFreeChoice()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(p2, t3), new Arc(t3, p1),
            new Arc(p1, t2), new Arc(t2, p3), new Arc(p3, t4), new Arc(t4, p1)
        }, "SM");

        var cls = net.Classify();
        Assert.True(cls.HasFlag(NetClass.StateMachine));
        Assert.False(cls.HasFlag(NetClass.MarkedGraph));
        Assert.True(cls.HasFlag(NetClass.FreeChoice));
        Assert.True(cls.HasFlag(NetClass.ExtendedFreeChoice));
        Assert.True(cls.HasFlag(NetClass.AsymmetricChoice));
        Assert.True(cls.HasFlag(NetClass.Conservative));
        Assert.True(cls.HasFlag(NetClass.Consistent));
    }

    /// <summary>
    /// Murata (1989, §IV-A): Marked Graph with fork-join synchronization (not a State Machine).
    /// </summary>
    [Fact]
    public void ForkJoinMarkedGraph_NotStateMachine_IsFreeChoice()
    {
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var tFork = new PetriTransition("tFork");
        var tJoin = new PetriTransition("tJoin");

        var net = new PetriNet(new[]
        {
            new Arc(p0, tFork), new Arc(tFork, p1), new Arc(tFork, p2),
            new Arc(p1, tJoin), new Arc(p2, tJoin), new Arc(tJoin, p0)
        }, "MG");

        var cls = net.Classify();
        Assert.False(cls.HasFlag(NetClass.StateMachine));
        Assert.True(cls.HasFlag(NetClass.MarkedGraph));
        Assert.True(cls.HasFlag(NetClass.FreeChoice));
        Assert.True(cls.HasFlag(NetClass.ExtendedFreeChoice));
        Assert.True(cls.HasFlag(NetClass.AsymmetricChoice));
        Assert.True(cls.HasFlag(NetClass.Conservative));
        Assert.True(cls.HasFlag(NetClass.Consistent));
    }

    /// <summary>
    /// Desel and Esparza (1995): Free-Choice net that is neither a State Machine nor a Marked Graph.
    /// </summary>
    [Fact]
    public void PureFreeChoice_NeitherStateMachineNorMarkedGraph()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var p4 = new Place("p4");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        // p1 branches to t1 (forks p2, p3 -> joined by t3 -> p1) or t2 -> p4 -> t4 -> p1.
        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(t1, p3),
            new Arc(p2, t3), new Arc(p3, t3), new Arc(t3, p1),
            new Arc(p1, t2), new Arc(t2, p4), new Arc(p4, t4), new Arc(t4, p1)
        }, "FC");

        Assert.True(net.IsOrdinary());
        Assert.True(net.IsPure());
        Assert.False(net.IsStateMachine());
        Assert.False(net.IsMarkedGraph());
        Assert.True(net.IsFreeChoice());
        Assert.True(net.IsExtendedFreeChoice());
        Assert.True(net.IsAsymmetricChoice());
    }

    /// <summary>
    /// Murata (1989, §IV-A) &amp; Desel-Esparza (1995, Def. 2.2):
    /// Extended Free Choice but NOT Free Choice: p1• = p2• = {t1, t2}.
    /// </summary>
    [Fact]
    public void ExtendedFreeChoice_NotFreeChoice()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(p2, t1), new Arc(t1, p1), new Arc(t1, p2),
            new Arc(p1, t2), new Arc(p2, t2), new Arc(t2, p1), new Arc(t2, p2)
        }, "EFC");

        Assert.True(net.IsOrdinary());
        Assert.False(net.IsPure());
        Assert.False(net.IsFreeChoice());
        Assert.True(net.IsExtendedFreeChoice());
        Assert.True(net.IsAsymmetricChoice());
    }

    /// <summary>
    /// Murata (1989, §IV-A): Asymmetric Choice (Simple) net that is NOT Extended Free Choice:
    /// p1• = {t1, t2}, p2• = {t1} (p2• ⊊ p1•).
    /// </summary>
    [Fact]
    public void AsymmetricChoice_NotExtendedFreeChoice()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(p2, t1), new Arc(t1, p3),
            new Arc(p1, t2), new Arc(t2, p2)
        }, "AC");

        Assert.True(net.IsOrdinary());
        Assert.True(net.IsPure());
        Assert.False(net.IsFreeChoice());
        Assert.False(net.IsExtendedFreeChoice());
        Assert.True(net.IsAsymmetricChoice());
    }

    /// <summary>
    /// Classic non-Asymmetric-Choice ordinary net: p1• = {t1, t2}, p2• = {t2, t3}.
    /// </summary>
    [Fact]
    public void NonAsymmetricChoice_OrdinaryNet()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p3),
            new Arc(p1, t2), new Arc(p2, t2), new Arc(t2, p3),
            new Arc(p2, t3), new Arc(t3, p3)
        }, "NonAC");

        Assert.True(net.IsOrdinary());
        Assert.True(net.IsPure());
        Assert.False(net.IsFreeChoice());
        Assert.False(net.IsExtendedFreeChoice());
        Assert.False(net.IsAsymmetricChoice());
    }

    /// <summary>
    /// Non-ordinary net (weight &gt; 1): SM, MG, FC, EFC, and AC all require Ordinary nets and must be false,
    /// while Pure, Conservative, and Consistent remain independent.
    /// </summary>
    [Fact]
    public void NonOrdinaryWeightedCycle_ExcludesOrdinarySubclasses()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(new[]
        {
            new Arc(p1, t1, 2), new Arc(t1, p2, 2),
            new Arc(p2, t2, 2), new Arc(t2, p1, 2)
        }, "WeightedCycle");

        Assert.False(net.IsOrdinary());
        Assert.True(net.IsPure());
        Assert.False(net.IsStateMachine());
        Assert.False(net.IsMarkedGraph());
        Assert.False(net.IsFreeChoice());
        Assert.False(net.IsExtendedFreeChoice());
        Assert.False(net.IsAsymmetricChoice());

        var cls = net.Classify();
        Assert.Equal(NetClass.Pure | NetClass.Conservative | NetClass.Consistent, cls);
    }

    public static IEnumerable<object[]> RandomSeeds() =>
        Enumerable.Range(0, 50).Select(i => new object[] { 6400 + i });

    [Theory, MemberData(nameof(RandomSeeds))]
    public void RandomNets_ClassificationHierarchyAndHelperConsistency(int seed)
    {
        var rng = new Random(seed);
        var places = Enumerable.Range(0, rng.Next(2, 6)).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, rng.Next(2, 6)).Select(i => new PetriTransition($"t{i}")).ToArray();
        var arcs = new List<Arc>();
        bool forceOrdinary = (seed & 1) == 0;

        foreach (var p in places)
        {
            foreach (var t in transitions)
            {
                if (rng.NextDouble() < 0.30) arcs.Add(new Arc(p, t, forceOrdinary ? 1u : (uint)rng.Next(1, 3)));
                if (rng.NextDouble() < 0.30) arcs.Add(new Arc(t, p, forceOrdinary ? 1u : (uint)rng.Next(1, 3)));
            }
        }

        foreach (var p in places.Where(p => !arcs.Any(a => Equals(a.N1, p) || Equals(a.N2, p))))
            arcs.Add(new Arc(p, transitions[rng.Next(transitions.Length)], 1));
        foreach (var t in transitions.Where(t => !arcs.Any(a => Equals(a.N1, t) || Equals(a.N2, t))))
            arcs.Add(new Arc(t, places[rng.Next(places.Length)], 1));

        var net = new PetriNet(arcs, $"ClsRnd{seed}");
        var cls = net.Classify();

        // Classify() agrees with every boolean helper.
        Assert.Equal(net.IsOrdinary(), cls.HasFlag(NetClass.Ordinary));
        Assert.Equal(net.IsPure(), cls.HasFlag(NetClass.Pure));
        Assert.Equal(net.IsStateMachine(), cls.HasFlag(NetClass.StateMachine));
        Assert.Equal(net.IsMarkedGraph(), cls.HasFlag(NetClass.MarkedGraph));
        Assert.Equal(net.IsFreeChoice(), cls.HasFlag(NetClass.FreeChoice));
        Assert.Equal(net.IsExtendedFreeChoice(), cls.HasFlag(NetClass.ExtendedFreeChoice));
        Assert.Equal(net.IsAsymmetricChoice(), cls.HasFlag(NetClass.AsymmetricChoice));
        Assert.Equal(net.IsConservative(), cls.HasFlag(NetClass.Conservative));
        Assert.Equal(net.IsConsistent(), cls.HasFlag(NetClass.Consistent));

        // Classical subclass hierarchy (Murata 1989, Fig. 17).
        if (net.IsStateMachine()) Assert.True(net.IsFreeChoice());
        if (net.IsMarkedGraph()) Assert.True(net.IsFreeChoice());
        if (net.IsFreeChoice()) Assert.True(net.IsExtendedFreeChoice());
        if (net.IsExtendedFreeChoice()) Assert.True(net.IsAsymmetricChoice());
        if (net.IsAsymmetricChoice()) Assert.True(net.IsOrdinary());
    }
}
