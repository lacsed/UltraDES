#nullable enable
using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriNet")]
public class TimedEventGraphTests
{
    [Fact]
    public void TwoMachineManufacturingLine_WithInputAndOutput_ExtractsExpectedStructureAndArcs()
    {
        // Two-machine flow shop with exogenous input u, output y, finite buffer of capacity 2,
        // and machine availability loops (Baccelli et al. 1992, Chapter 2).
        var u = new PetriTransition("u");
        var x1 = new PetriTransition("x1");
        var x2 = new PetriTransition("x2");
        var y = new PetriTransition("y");

        var pIn = new Place("pIn");     // u -> x1, tau=0, m0=0
        var pM1 = new Place("pM1");     // x1 -> x1 (self-loop), tau=3.5, m0=1
        var p12 = new Place("p12");     // x1 -> x2, tau=1.0, m0=0
        var pBuf = new Place("pBuf");   // x2 -> x1 (buffer space), tau=0, m0=2
        var pM2 = new Place("pM2");     // x2 -> x2 (self-loop), tau=5.0, m0=1
        var pOut = new Place("pOut");   // x2 -> y, tau=0.5, m0=0

        var net = new PetriNet(
            new[]
            {
                new Arc(u, pIn), new Arc(pIn, x1),
                new Arc(x1, pM1), new Arc(pM1, x1),
                new Arc(x1, p12), new Arc(p12, x2),
                new Arc(x2, pBuf), new Arc(pBuf, x1),
                new Arc(x2, pM2), new Arc(pM2, x2),
                new Arc(x2, pOut), new Arc(pOut, y)
            },
            "TwoMachineLine");

        var m0 = new PetriMarking(new (Place, uint)[]
        {
            (pM1, 1u),
            (pBuf, 2u),
            (pM2, 1u)
        });

        var holdingTimes = new Dictionary<Place, double>
        {
            [pM1] = 3.5,
            [p12] = 1.0,
            [pM2] = 5.0,
            [pOut] = 0.5
            // pIn and pBuf intentionally omitted -> default to 0.0
        };

        var firingTimes = new Dictionary<PetriTransition, double>
        {
            [x1] = 0.25
        };

        Assert.True(TimedEventGraph.TryCreate(net, m0, holdingTimes, firingTimes, out var teg, out var error));
        Assert.Null(error);
        Assert.NotNull(teg);

        Assert.Equal("TwoMachineLine", teg!.Name);
        Assert.Same(net, teg.Net);
        Assert.Equal(m0, teg.InitialMarking);

        // Deterministic ordinal ordering.
        Assert.Equal(new[] { u, x1, x2, y }, teg.Transitions);
        Assert.Equal(new[] { p12, pBuf, pIn, pM1, pM2, pOut }, teg.Places);

        // Source and sink transitions.
        Assert.Equal(new[] { u }, teg.SourceTransitions);
        Assert.Equal(new[] { y }, teg.SinkTransitions);

        // Timings and initial tokens.
        Assert.Equal(0.0, teg.HoldingTime(pIn));
        Assert.Equal(0.0, teg.HoldingTime(pBuf));
        Assert.Equal(3.5, teg.HoldingTime(pM1));
        Assert.Equal(5.0, teg.HoldingTime(pM2));

        Assert.Equal(0.25, teg.FiringTime(x1));
        Assert.Equal(0.0, teg.FiringTime(x2));
        Assert.Equal(0.0, teg.FiringTime(u));
        Assert.Equal(0.0, teg.FiringTime(y));

        Assert.Equal(2u, teg.InitialTokens(pBuf));
        Assert.Equal(0u, teg.InitialTokens(pIn));
        Assert.Equal(2u, teg.MaxTokens);

        // Collapsed transition-to-transition arcs.
        Assert.Equal(6, teg.Arcs.Count);
        Assert.Contains(new TimedEventGraphArc(u, x1, pIn, 0.0, 0u), teg.Arcs);
        Assert.Contains(new TimedEventGraphArc(x1, x1, pM1, 3.5, 1u), teg.Arcs);
        Assert.Contains(new TimedEventGraphArc(x1, x2, p12, 1.0, 0u), teg.Arcs);
        Assert.Contains(new TimedEventGraphArc(x2, x1, pBuf, 0.0, 2u), teg.Arcs);
        Assert.Contains(new TimedEventGraphArc(x2, x2, pM2, 5.0, 1u), teg.Arcs);
        Assert.Contains(new TimedEventGraphArc(x2, y, pOut, 0.5, 0u), teg.Arcs);
    }

    [Fact]
    public void CyclicManufacturingCell_AutonomousMarkedGraph_HasNoSourcesOrSinks()
    {
        // Closed cyclic manufacturing cell with 3 pallets circulating across 2 synchronized machines
        // (Baccelli et al. 1992, §2.5).
        var tLoad = new PetriTransition("tLoad");
        var tProc = new PetriTransition("tProc");
        var tUnload = new PetriTransition("tUnload");

        var p1 = new Place("p1");       // tLoad -> tProc, tau = 2.0, m0 = 0
        var p2 = new Place("p2");       // tProc -> tUnload, tau = 4.0, m0 = 1
        var pPallet = new Place("pPallet"); // tUnload -> tLoad, tau = 1.0, m0 = 3
        var pRobot = new Place("pRobot");   // tUnload -> tLoad (parallel place!), tau = 0.5, m0 = 1

        var net = new PetriNet(
            new[]
            {
                new Arc(tLoad, p1), new Arc(p1, tProc),
                new Arc(tProc, p2), new Arc(p2, tUnload),
                new Arc(tUnload, pPallet), new Arc(pPallet, tLoad),
                new Arc(tUnload, pRobot), new Arc(pRobot, tLoad)
            },
            "CyclicCell");

        var m0 = new PetriMarking(new (Place, uint)[] { (p2, 1u), (pPallet, 3u), (pRobot, 1u) });
        var holdings = new Dictionary<Place, double>
        {
            [p1] = 2.0,
            [p2] = 4.0,
            [pPallet] = 1.0,
            [pRobot] = 0.5
        };

        var teg = new TimedEventGraph(net, m0, holdings);

        Assert.Empty(teg.SourceTransitions);
        Assert.Empty(teg.SinkTransitions);
        Assert.Equal(3u, teg.MaxTokens);
        Assert.Equal(4, teg.Arcs.Count);

        // Two distinct arcs between tUnload and tLoad via different places are both preserved.
        var returnArcs = teg.Arcs.Where(a => a.From == tUnload && a.To == tLoad).ToArray();
        Assert.Equal(2, returnArcs.Length);

        var (from, to, via, hold, tokens) = returnArcs[0];
        Assert.Equal(tUnload, from);
        Assert.Equal(tLoad, to);
        Assert.Equal(pPallet, via);
        Assert.Equal(1.0, hold);
        Assert.Equal(3u, tokens);

        // Unknown place/transition queries throw ArgumentException.
        Assert.Throws<ArgumentException>(() => teg.HoldingTime(new Place("unknown")));
        Assert.Throws<ArgumentException>(() => teg.InitialTokens(new Place("unknown")));
        Assert.Throws<ArgumentException>(() => teg.FiringTime(new PetriTransition("unknown")));
        Assert.Throws<ArgumentNullException>(() => teg.HoldingTime(null!));
        Assert.Throws<ArgumentNullException>(() => teg.InitialTokens(null!));
        Assert.Throws<ArgumentNullException>(() => teg.FiringTime(null!));
    }

    [Fact]
    public void ValidationFailures_NonMarkedGraphsAndInvalidTimings_RejectedByCtorAndTryCreate()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var emptyHolding = new Dictionary<Place, double>();
        var m0 = new PetriMarking(new (Place, uint)[] { (p, 1u) });

        // 1. Place with 2 outputs (conflict / choice — not a marked graph).
        var choiceNet = new PetriNet(
            new[] { new Arc(t1, p), new Arc(p, t1), new Arc(p, t2) },
            "Choice");
        Assert.False(TimedEventGraph.TryCreate(choiceNet, m0, emptyHolding, out var g1, out var err1));
        Assert.Null(g1);
        Assert.NotNull(err1);
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(choiceNet, m0, emptyHolding));

        // 2. Place with 2 inputs (merge — not a marked graph).
        var mergeNet = new PetriNet(
            new[] { new Arc(t1, p), new Arc(t2, p), new Arc(p, t1) },
            "Merge");
        Assert.False(TimedEventGraph.TryCreate(mergeNet, m0, emptyHolding, out _, out _));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(mergeNet, m0, emptyHolding));

        // 3. Place with 0 outputs (sink place — not a marked graph).
        var deadPlaceNet = new PetriNet(new[] { new Arc(t1, p) }, "DeadPlace");
        Assert.False(TimedEventGraph.TryCreate(deadPlaceNet, m0, emptyHolding, out _, out _));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(deadPlaceNet, m0, emptyHolding));

        // 4. Non-ordinary arc (weight = 2).
        var weightedNet = new PetriNet(
            new[] { new Arc(t1, p, 2), new Arc(p, t1, 1) },
            "Weighted");
        Assert.False(TimedEventGraph.TryCreate(weightedNet, m0, emptyHolding, out _, out _));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(weightedNet, m0, emptyHolding));

        // Valid simple marked graph for timing & marking error tests.
        var validNet = new PetriNet(
            new[] { new Arc(t1, p), new Arc(p, t2), new Arc(t2, q), new Arc(q, t1) },
            "Valid");

        // 5. Negative, NaN, and infinite holding times.
        Assert.False(TimedEventGraph.TryCreate(validNet, m0, new Dictionary<Place, double> { [p] = -0.1 }, out _, out _));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(validNet, m0, new Dictionary<Place, double> { [p] = -1.0 }));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(validNet, m0, new Dictionary<Place, double> { [p] = double.NaN }));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(validNet, m0, new Dictionary<Place, double> { [p] = double.PositiveInfinity }));

        // 6. Negative, NaN, and infinite firing times.
        Assert.False(TimedEventGraph.TryCreate(validNet, m0, emptyHolding, new Dictionary<PetriTransition, double> { [t1] = -2.0 }, out _, out _));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(validNet, m0, emptyHolding, new Dictionary<PetriTransition, double> { [t1] = double.NaN }));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(validNet, m0, emptyHolding, new Dictionary<PetriTransition, double> { [t1] = double.PositiveInfinity }));

        // 7. Omega initial marking.
        var omega = new PetriMarking(new (Place, uint?)[] { (p, null) });
        Assert.False(TimedEventGraph.TryCreate(validNet, omega, emptyHolding, out _, out _));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(validNet, omega, emptyHolding));

        // 8. Null arguments.
        Assert.False(TimedEventGraph.TryCreate(null!, m0, emptyHolding, out _, out _));
        Assert.False(TimedEventGraph.TryCreate(validNet, null!, emptyHolding, out _, out _));
        Assert.False(TimedEventGraph.TryCreate(validNet, m0, null!, out _, out _));
        Assert.Throws<ArgumentNullException>(() => new TimedEventGraph(null!, m0, emptyHolding));
        Assert.Throws<ArgumentNullException>(() => new TimedEventGraph(validNet, null!, emptyHolding));
        Assert.Throws<ArgumentNullException>(() => new TimedEventGraph(validNet, m0, null!));
    }
}
