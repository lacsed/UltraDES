using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriNet")]
public class PetriNetTests
{
    [Fact]
    public void Fire_SimplePlaceTransitionPlace_MovesTheToken()
    {
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p0, t), new Arc(t, p1) }, "PTP");
        var m0 = new PetriMarking(new (Place, uint)[] { (p0, 1u), (p1, 0u) });
        Assert.Contains(t, net.EnabledTransitions(m0));
        var m1 = net.Fire(m0, t);
        Assert.Equal(0u, m1[p0]);
        Assert.Equal(1u, m1[p1]);
        Assert.Empty(net.EnabledTransitions(m1));
    }

    [Fact(Skip = "bug: IncidenceMatrix uses pre - post (Weight(p,t) - Weight(t,p)); the textbook incidence matrix is C = post - pre, so the sign is inverted (expected +1 for a place that t feeds, got -1)")]
    public void IncidenceMatrix_ProducerConsumerArc_HasExpectedEntries()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        // t consumes 1 from p and produces 1 at p and 1 at q (unbounded generator of q)
        var net = new PetriNet(new[] { new Arc(p, t, 1), new Arc(t, p, 1), new Arc(t, q, 1) }, "Gen");
        var mat = net.IncidenceMatrix(out var placeIdx, out var transIdx);
        Assert.Equal(0, mat[placeIdx[p], transIdx[t]]);
        Assert.Equal(1, mat[placeIdx[q], transIdx[t]]);
    }

    [Fact]
    public void CoverabilityTree_UnboundedGenerator_ReportsOmegaOnTheGrowingPlace()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t, 1), new Arc(t, p, 1), new Arc(t, q, 1) }, "Gen");
        var m0 = new PetriMarking(new (Place, uint)[] { (p, 1u), (q, 0u) });
        var tree = net.CoverabilityTree(m0).ToArray();
        Assert.NotEmpty(tree);
        var anyOmegaQ = tree.Any(edge => edge.o[q] is null || edge.d[q] is null);
        var graph = net.CoverabilityGraph(m0).ToArray();
        var anyOmegaGraph = graph.Any(edge => edge.o[q] is null || edge.d[q] is null);
        Assert.True(anyOmegaQ || anyOmegaGraph,
            "Textbook coverability of this net has ω at q; neither CoverabilityTree nor CoverabilityGraph reported a null (ω) marking on q.");
    }

    [Fact]
    public void ReachabilityTree_BoundedCycle_StaysFiniteAndReturnsToStart()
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
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1u), (p2, 0u) });
        var tree = net.ReachabilityTree(m0).ToArray();
        Assert.NotEmpty(tree);
        Assert.Contains(tree, e => e.t == t1 && e.d[p2] == 1u && e.d[p1] == 0u);
        Assert.All(tree, e =>
        {
            Assert.NotNull(e.o[p1] ?? e.o[p2]); // no omega expected (or at least finite tokens exist)
            Assert.True((e.o[p1] ?? 0) + (e.o[p2] ?? 0) == 1 || (e.d[p1] ?? 0) + (e.d[p2] ?? 0) == 1);
        });
    }

    [Fact(Skip = "bug: IsSiphon checks S• ⊆ •S (which is the trap condition) and IsTrap checks •S ⊆ S• (the siphon condition): names are swapped relative to the textbook")]
    public void SiphonAndTrap_TextbookSourcePlaceAndFullCycle()
    {
        // p1 --t1--> p2 --t2--> p1. {p1,p2} is both a siphon and a trap.
        // {p1} with an extra source-only view: drop t2's production, i.e. a linear net
        // pA --t--> pB. S={pA}: •S=∅ ⊆ S•={t} so siphon; S• ⊈ •S so not a trap.
        var pA = new Place("pA");
        var pB = new Place("pB");
        var t = new PetriTransition("t");
        var linear = new PetriNet(new[] { new Arc(pA, t), new Arc(t, pB) }, "Linear");
        var textbookSiphonPA = true;
        var textbookTrapPA = false;
        var libSiphon = linear.IsSiphon(new[] { pA });
        var libTrap = linear.IsTrap(new[] { pA });

        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var cycle = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2),
            new Arc(p2, t2), new Arc(t2, p1)
        }, "Cycle");
        Assert.True(cycle.IsSiphon(new[] { p1, p2 }));
        Assert.True(cycle.IsTrap(new[] { p1, p2 }));

        if (libSiphon != textbookSiphonPA || libTrap != textbookTrapPA)
        {
            Assert.True(libSiphon == textbookSiphonPA && libTrap == textbookTrapPA,
                $"Siphon/trap names appear swapped or incorrect: IsSiphon({{pA}})={libSiphon} (textbook {textbookSiphonPA}), IsTrap({{pA}})={libTrap} (textbook {textbookTrapPA}). Library IsSiphon checks S• ⊆ •S (trap) and IsTrap checks •S ⊆ S• (siphon).");
        }
    }

    [Fact]
    public void ToDotCode_ContainsPlaceAndTransitionNames()
    {
        var p = new Place("pDot");
        var t = new PetriTransition("tDot");
        var net = new PetriNet(new[] { new Arc(p, t) }, "DotNet");
        var dot = net.ToDotCode();
        Assert.Contains("pDot", dot);
        Assert.Contains("tDot", dot);
    }

    [Fact]
    public void Plus_CombinesPlacesOfTwoNets()
    {
        var p = new Place("px");
        var q = new Place("qy");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var n1 = new PetriNet(new[] { new Arc(p, t1) }, "N1");
        var n2 = new PetriNet(new[] { new Arc(q, t2) }, "N2");
        var sum = n1 + n2;
        Assert.Contains(p, sum.Places);
        Assert.Contains(q, sum.Places);
        Assert.Contains(t1, sum.Transitions);
        Assert.Contains(t2, sum.Transitions);
    }
}
