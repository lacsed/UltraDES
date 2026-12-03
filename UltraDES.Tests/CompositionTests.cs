using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Composition")]
public class CompositionTests
{
    private static (DFA m1, DFA m2, DFA buf, Event a1, Event b1, Event a2, Event b2) BuildSmallFactory()
    {
        var a1 = new Event("a1", Controllability.Controllable);
        var b1 = new Event("b1", Controllability.Uncontrollable);
        var a2 = new Event("a2", Controllability.Controllable);
        var b2 = new Event("b2", Controllability.Uncontrollable);

        var m1i = new State("I1", Marking.Marked);
        var m1w = new State("W1", Marking.Unmarked);
        var m2i = new State("I2", Marking.Marked);
        var m2w = new State("W2", Marking.Unmarked);
        var be = new State("E", Marking.Marked);
        var bf = new State("F", Marking.Unmarked);

        var m1 = new DFA(new Transition[] { (m1i, a1, m1w), (m1w, b1, m1i) }, m1i, "M1");
        var m2 = new DFA(new Transition[] { (m2i, a2, m2w), (m2w, b2, m2i) }, m2i, "M2");
        var buf = new DFA(new Transition[] { (be, b1, bf), (bf, a2, be) }, be, "B");
        return (m1, m2, buf, a1, b1, a2, b2);
    }

    [Fact]
    public void ParallelComposition_SharedAndPrivateEvents_MatchesHandBuiltExpectedDfa()
    {
        // G1 over {a, b}: x0(M) --a--> x1(U) --b--> x0(M)
        // G2 over {b, c}: y0(M) --b--> y1(U) --c--> y0(M)
        // Shared: b; Private: a (G1), c (G2).
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var y0 = new State("y0", Marking.Marked);
        var y1 = new State("y1", Marking.Unmarked);

        var g1 = new DFA(new Transition[] { (x0, a, x1), (x1, b, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, b, y1), (y1, c, y0) }, y0, "G2");

        var comp = g1.ParallelCompositionWith(g2);

        // Hand-derived expected DFA:
        // (x0,y0)[M] --a--> (x1,y0)[U] --b--> (x0,y1)[U] --c--> (x0,y0)[M]
        //                                       |a                 ^c
        //                                       v                  |
        //                                     (x1,y1)[U] ----------+ (to (x1,y0))
        var e00 = new State("00", Marking.Marked);
        var e10 = new State("10", Marking.Unmarked);
        var e01 = new State("01", Marking.Unmarked);
        var e11 = new State("11", Marking.Unmarked);
        var expected = new DFA(
            new Transition[]
            {
                (e00, a, e10),
                (e10, b, e01),
                (e01, a, e11),
                (e01, c, e00),
                (e11, c, e10)
            },
            e00,
            "Expected");

        Assert.Equal(4, comp.Size);
        Assert.Equal(4, comp.States.Count());
        Assert.Single(comp.MarkedStates);
        Assert.Equal(5, comp.Transitions.Count());
        Assert.Equal(new HashSet<AbstractEvent> { a, b, c }, comp.Events.ToHashSet());
        Assert.True(AreLanguageEquivalent(expected, comp));

        // Concrete word checks
        Assert.Equal((true, true), RunWord(comp));
        Assert.Equal((true, false), RunWord(comp, a));
        Assert.Equal((true, false), RunWord(comp, a, b));
        Assert.Equal((true, true), RunWord(comp, a, b, c));
        Assert.Equal((true, false), RunWord(comp, a, b, a));
        Assert.Equal((true, false), RunWord(comp, a, b, a, c));
        Assert.Equal((true, false), RunWord(comp, a, b, a, c, b));
        Assert.Equal((true, true), RunWord(comp, a, b, a, c, b, c));
        Assert.Equal((false, false), RunWord(comp, b));
        Assert.Equal((false, false), RunWord(comp, c));
    }

    [Fact]
    public void ParallelComposition_RemoveNoAccessibleStates_TrueVsFalse()
    {
        // Both over {a, b}: G1: x0(M) --a--> x1(U) --b--> x0(M), G2: y0(M) --a--> y1(M) --b--> y0(M)
        // Reachable states: {(x0,y0)[M], (x1,y1)[U]} (size 2).
        // Full Cartesian product: 4 states.
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var y0 = new State("y0", Marking.Marked);
        var y1 = new State("y1", Marking.Marked);

        var g1 = new DFA(new Transition[] { (x0, a, x1), (x1, b, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, a, y1), (y1, b, y0) }, y0, "G2");

        var full = g1.Clone().ParallelCompositionWith(g2.Clone(), removeNoAccessibleStates: false);
        var accessible = g1.Clone().ParallelCompositionWith(g2.Clone(), removeNoAccessibleStates: true);

        Assert.Equal(4, full.Size);
        Assert.Equal(4, full.States.Count());
        // Marked states in full Cartesian product: (x0,y0) and (x0,y1) -> 2 marked states.
        Assert.Equal(2, full.MarkedStates.Count());

        Assert.Equal(2, accessible.Size);
        Assert.Equal(2, accessible.States.Count());
        Assert.Single(accessible.MarkedStates);

        Assert.True(AreLanguageEquivalent(full, accessible));
        Assert.True(AreLanguageEquivalent(full.AccessiblePart, accessible));
        Assert.Equal(2, full.AccessiblePart.Size);

        // Static IEnumerable overload with removeNoAccessibleStates: false
        var staticFull = DFA.ParallelComposition(new[] { g1.Clone(), g2.Clone() }, removeNoAccessibleStates: false);
        Assert.Equal(4, staticFull.Size);
        Assert.True(AreLanguageEquivalent(staticFull, accessible));
    }

    [Fact]
    public void ParallelComposition_SmallFactory_AllOverloadsAgreeAndMatchExactCounts()
    {
        var (m1, m2, buf, a1, b1, a2, b2) = BuildSmallFactory();

        // M1 || M2 (disjoint alphabets): 2 * 2 = 4 states, 1 marked, 8 transitions.
        var m12 = m1.Clone().ParallelCompositionWith(m2.Clone());
        Assert.Equal(4, m12.Size);
        Assert.Single(m12.MarkedStates);
        Assert.Equal(8, m12.Transitions.Count());

        // M1 || M2 || B: all 8 states reachable, 1 marked state (I1,I2,E), 12 transitions.
        var byStaticEnum = DFA.ParallelComposition(new[] { m1.Clone(), m2.Clone(), buf.Clone() });
        var byStaticParams = DFA.ParallelComposition(m1.Clone(), m2.Clone(), buf.Clone());
        var byInstParams = m1.Clone().ParallelCompositionWith(m2.Clone(), buf.Clone());
        var byInstEnum = m1.Clone().ParallelCompositionWith((IEnumerable<DFA>)new[] { m2.Clone(), buf.Clone() });
        var byChained = m1.Clone().ParallelCompositionWith(m2.Clone()).ParallelCompositionWith(buf.Clone());

        foreach (var comp in new[] { byStaticEnum, byStaticParams, byInstParams, byInstEnum, byChained })
        {
            Assert.Equal(8, comp.Size);
            Assert.Equal(8, comp.States.Count());
            Assert.Single(comp.MarkedStates);
            Assert.Equal(12, comp.Transitions.Count());
            Assert.Equal(new HashSet<AbstractEvent> { a1, b1, a2, b2 }, comp.Events.ToHashSet());
            Assert.True(AreLanguageEquivalent(byStaticEnum, comp));
        }

        // Buffer prevents a2 before b1, and prevents second b1 before a2.
        Assert.Equal((false, false), RunWord(byStaticEnum, a2));
        Assert.Equal((true, false), RunWord(byStaticEnum, a1, b1));
        Assert.Equal((true, false), RunWord(byStaticEnum, a1, b1, a1));
        Assert.Equal((false, false), RunWord(byStaticEnum, a1, b1, a1, b1)); // buffer overflow blocked
        Assert.Equal((true, true), RunWord(byStaticEnum, a1, b1, a2, b2));
    }

    [Fact]
    public void ParallelComposition_MarkingRequiresBothComponentsMarked()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var y0 = new State("y0", Marking.Unmarked);
        var y1 = new State("y1", Marking.Marked);

        var g1 = new DFA(new Transition[] { (x0, a, x1), (x1, a, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, b, y1), (y1, b, y0) }, y0, "G2");

        var comp = g1.ParallelCompositionWith(g2);
        Assert.Equal(4, comp.Size);
        Assert.Single(comp.MarkedStates); // Only (x0, y1) is marked
        Assert.Equal((true, false), RunWord(comp));         // (x0[M], y0[U]) -> U
        Assert.Equal((true, false), RunWord(comp, a));      // (x1[U], y0[U]) -> U
        Assert.Equal((true, true), RunWord(comp, b));       // (x0[M], y1[M]) -> M
        Assert.Equal((true, false), RunWord(comp, a, b));   // (x1[U], y1[M]) -> U
    }

    [Fact]
    public void ParallelComposition_AlgebraicLaws_CommutativityAssociativityIdempotenceIdentity()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Uncontrollable);

        DFA MakeG1()
        {
            var s0 = new State("s0", Marking.Marked);
            var s1 = new State("s1", Marking.Unmarked);
            return new DFA(new Transition[] { (s0, a, s1), (s1, b, s0) }, s0, "G1");
        }

        DFA MakeG2()
        {
            var t0 = new State("t0", Marking.Marked);
            var t1 = new State("t1", Marking.Unmarked);
            return new DFA(new Transition[] { (t0, b, t1), (t1, c, t0) }, t0, "G2");
        }

        DFA MakeG3()
        {
            var u0 = new State("u0", Marking.Marked);
            var u1 = new State("u1", Marking.Unmarked);
            return new DFA(new Transition[] { (u0, c, u1), (u1, d, u0) }, u0, "G3");
        }

        // Commutativity: G1 || G2 == G2 || G1
        var g12 = MakeG1().ParallelCompositionWith(MakeG2());
        var g21 = MakeG2().ParallelCompositionWith(MakeG1());
        Assert.True(AreLanguageEquivalent(g12, g21));

        // Associativity: (G1 || G2) || G3 == G1 || (G2 || G3)
        var leftAssoc = MakeG1().ParallelCompositionWith(MakeG2()).ParallelCompositionWith(MakeG3());
        var rightAssoc = MakeG1().ParallelCompositionWith(MakeG2().ParallelCompositionWith(MakeG3()));
        Assert.True(AreLanguageEquivalent(leftAssoc, rightAssoc));

        // Self-composition (idempotence): G1 || G1 == G1
        var selfComp = MakeG1().ParallelCompositionWith(MakeG1());
        Assert.Equal(2, selfComp.Size);
        Assert.True(AreLanguageEquivalent(MakeG1(), selfComp));

        // Same instance composed with itself
        var g = MakeG1();
        var sameRefComp = g.ParallelCompositionWith(g);
        Assert.Equal(2, sameRefComp.Size);
        Assert.True(AreLanguageEquivalent(MakeG1(), sameRefComp));

        // Identity: 1-state marked DFA with empty alphabet
        var id = new DFA(Array.Empty<Transition>(), new State("id", Marking.Marked), "Id");
        Assert.True(AreLanguageEquivalent(MakeG1(), MakeG1().ParallelCompositionWith(id.Clone())));
        Assert.True(AreLanguageEquivalent(MakeG1(), id.Clone().ParallelCompositionWith(MakeG1())));
    }

    [Fact]
    public void Product_SameAlphabet_IntersectsLanguagesAcrossAllOverloads()
    {
        // G1: even number of a's over {a, b}
        // G2: even number of b's over {a, b}
        // G1 x G2: 4 states, 1 marked state (e0, f0), even a's AND even b's.
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);

        DFA MakeEvenA()
        {
            var e0 = new State("e0", Marking.Marked);
            var e1 = new State("e1", Marking.Unmarked);
            return new DFA(
                new Transition[] { (e0, a, e1), (e1, a, e0), (e0, b, e0), (e1, b, e1) },
                e0, "EvenA");
        }

        DFA MakeEvenB()
        {
            var f0 = new State("f0", Marking.Marked);
            var f1 = new State("f1", Marking.Unmarked);
            return new DFA(
                new Transition[] { (f0, b, f1), (f1, b, f0), (f0, a, f0), (f1, a, f1) },
                f0, "EvenB");
        }

        var p1 = DFA.Product(new[] { MakeEvenA(), MakeEvenB() });
        var p2 = DFA.Product(MakeEvenA(), MakeEvenB());
        var p3 = MakeEvenA().ProductWith(MakeEvenB());
        var p4 = MakeEvenA().ProductWith((IEnumerable<DFA>)new[] { MakeEvenB() });
        var pRev = MakeEvenB().ProductWith(MakeEvenA());

        foreach (var p in new[] { p1, p2, p3, p4, pRev })
        {
            Assert.Equal(4, p.Size);
            Assert.Single(p.MarkedStates);
            Assert.True(AreLanguageEquivalent(p1, p));
        }

        // Verify exact language on all words up to length 5
        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b }, 5))
        {
            var expectedMarked = w.Count(e => e == a) % 2 == 0 && w.Count(e => e == b) % 2 == 0;
            Assert.Equal((true, expectedMarked), RunWord(p1, w));
        }

        // Product with self equals original
        var selfProd = MakeEvenA().ProductWith(MakeEvenA());
        Assert.Equal(2, selfProd.Size);
        Assert.True(AreLanguageEquivalent(MakeEvenA(), selfProd));

        // Empty list returns null
        Assert.Null(DFA.Product(Array.Empty<DFA>()));
    }

    [Fact(Skip = "bug: Product enables private events (a of G1, b of G2) instead of only the shared alphabet; L(G1 x G2) is not L(G1) ∩ L(G2)")]
    public void Product_DifferentAlphabets_MustOnlyAllowSharedEvents()
    {
        // Textbook Product (Cassandras & Lafortune §2.3.1):
        // L(G1 x G2) = L(G1) \cap L(G2), L_m(G1 x G2) = L_m(G1) \cap L_m(G2).
        // Private events (a only in G1, b only in G2) must NOT be enabled in G1 x G2!
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Marked);
        var y0 = new State("y0", Marking.Marked);
        var y1 = new State("y1", Marking.Marked);

        var g1 = new DFA(new Transition[] { (x0, a, x0), (x0, c, x1), (x1, c, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, b, y0), (y0, c, y1), (y1, c, y0) }, y0, "G2");

        var prod = g1.ProductWith(g2);

        // Expected: only shared event c is allowed -> c*
        var e0 = new State("e0", Marking.Marked);
        var e1 = new State("e1", Marking.Marked);
        var expected = new DFA(new Transition[] { (e0, c, e1), (e1, c, e0) }, e0, "Expected");

        Assert.Equal(2, prod.Size);
        Assert.Equal((false, false), RunWord(prod, a));
        Assert.Equal((false, false), RunWord(prod, b));
        Assert.Equal((true, true), RunWord(prod, c));
        Assert.Equal((true, true), RunWord(prod, c, c));
        Assert.True(AreLanguageEquivalent(expected, prod));
    }

    [Fact]
    public void RandomParallelComposition_EqualsIntersectionOfInverseProjections()
    {
        // Property: For any DFAs G1 (alphabet E1), G2 (alphabet E2), with E = E1 \cup E2:
        // L(G1 || G2) = P1^{-1}(L(G1)) \cap P2^{-1}(L(G2))
        // L_m(G1 || G2) = P1^{-1}(L_m(G1)) \cap P2^{-1}(L_m(G2))
        var rng = new Random(202601);
        var pool = new AbstractEvent[]
        {
            new Event("e0", Controllability.Controllable),
            new Event("e1", Controllability.Uncontrollable),
            new Event("e2", Controllability.Controllable),
            new Event("e3", Controllability.Uncontrollable)
        };

        for (var trial = 0; trial < 40; trial++)
        {
            var e1 = pool.Where(_ => rng.NextDouble() < 0.7).ToArray();
            var e2 = pool.Where(_ => rng.NextDouble() < 0.7).ToArray();
            if (e1.Length == 0) e1 = new[] { pool[0] };
            if (e2.Length == 0) e2 = new[] { pool[1] };

            var g1 = BuildRandomDfa(rng, e1, $"G1_{trial}", minStates: 2, maxStates: 5, edgeProb: 0.45);
            var g2 = BuildRandomDfa(rng, e2, $"G2_{trial}", minStates: 2, maxStates: 5, edgeProb: 0.45);

            var unionEvents = g1.Events.Union(g2.Events).Distinct().ToArray();

            var comp = g1.Clone().ParallelCompositionWith(g2.Clone());
            var inv1 = g1.Clone().InverseProjection(unionEvents);
            var inv2 = g2.Clone().InverseProjection(unionEvents);

            // Check on all words up to length 5 over union alphabet
            var (genComp, markComp) = CollectLanguages(comp, unionEvents, 5);
            var (genInv1, markInv1) = CollectLanguages(inv1, unionEvents, 5);
            var (genInv2, markInv2) = CollectLanguages(inv2, unionEvents, 5);

            genInv1.IntersectWith(genInv2);
            markInv1.IntersectWith(markInv2);

            Assert.True(genComp.SetEquals(genInv1), $"Trial {trial}: L(G1||G2) != L(InvP(G1)) \\cap L(InvP(G2))");
            Assert.True(markComp.SetEquals(markInv1), $"Trial {trial}: L_m(G1||G2) != L_m(InvP(G1)) \\cap L_m(InvP(G2))");

            // Also verify removeNoAccessibleStates: false has exact product size and equivalent AccessiblePart
            var compFull = g1.Clone().ParallelCompositionWith(g2.Clone(), removeNoAccessibleStates: false);
            Assert.Equal(g1.Size * g2.Size, compFull.Size);
            Assert.True(AreLanguageEquivalent(comp, compFull.AccessiblePart),
                $"Trial {trial}: AccessiblePart of full parallel composition disagrees.");
        }
    }
}
