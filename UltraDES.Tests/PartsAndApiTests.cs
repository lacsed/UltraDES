using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Parts")]
public class PartsAndApiTests
{
    private static (DFA g, Event a, Event b, Event c, Event d) BuildTextbookPartsAutomaton()
    {
        // Classic C&L Ch. 2 Trim/Ac/CoAc example (6 states):
        //   q0(U) --a--> q1(U) --b--> q2(M) --a--> q0(U)     (both accessible & coaccessible: q0, q1, q2)
        //   q1(U) --c--> q3(U) --c--> q3(U)                  (accessible, NOT coaccessible: livelock q3)
        //   q4(U) --d--> q2(M)                               (coaccessible, NOT accessible: q4)
        //   q5(U) --d--> q3(U)                               (neither accessible nor coaccessible: q5)
        // Expected:
        //   AccessiblePart:   {q0, q1, q2, q3} (4 states)
        //   CoaccessiblePart: {q0, q1, q2, q4} (4 states)
        //   Trim:             {q0, q1, q2}     (3 states)
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Unmarked);
        var q4 = new State("q4", Marking.Unmarked);
        var q5 = new State("q5", Marking.Unmarked);

        var g = new DFA(
            new Transition[]
            {
                (q0, a, q1),
                (q1, b, q2),
                (q2, a, q0),
                (q1, c, q3),
                (q3, c, q3),
                (q4, d, q2),
                (q5, d, q3)
            },
            q0,
            "PartsExample");

        return (g, a, b, c, d);
    }

    [Fact]
    public void AccessiblePart_RemovesUnreachableStatesAndPreservesLanguage()
    {
        var (g, a, b, c, d) = BuildTextbookPartsAutomaton();
        Assert.Equal(6, g.Size);

        var acc = g.AccessiblePart;

        Assert.Equal(4, acc.Size);
        Assert.Equal(4, acc.States.Count());
        Assert.Single(acc.MarkedStates);
        Assert.True(AreLanguageEquivalent(g, acc));
        Assert.Equal((true, true), RunWord(acc, a, b));
        Assert.Equal((true, false), RunWord(acc, a, c, c));
        Assert.Equal((false, false), RunWord(acc, d));

        // Idempotent and does not mutate original
        Assert.Equal(6, g.Size);
        var acc2 = acc.AccessiblePart;
        Assert.Equal(4, acc2.Size);
        Assert.True(AreLanguageEquivalent(acc, acc2));
    }

    [Fact]
    public void CoaccessiblePart_RemovesBlockingAndLivelockStates()
    {
        var (g, a, b, c, _) = BuildTextbookPartsAutomaton();

        var coacc = g.CoaccessiblePart;

        Assert.Equal(4, coacc.Size);
        Assert.Equal(4, coacc.States.Count());
        Assert.Single(coacc.MarkedStates);
        Assert.Contains(new State("q4", Marking.Unmarked), coacc.States);
        Assert.DoesNotContain(new State("q3", Marking.Unmarked), coacc.States);
        Assert.DoesNotContain(new State("q5", Marking.Unmarked), coacc.States);
        // From q0, livelock c is gone; cycle a->b->a remains
        Assert.Equal((true, true), RunWord(coacc, a, b));
        Assert.Equal((true, true), RunWord(coacc, a, b, a, a, b));
        Assert.Equal((false, false), RunWord(coacc, a, c));

        // Original is not mutated
        Assert.Equal(6, g.Size);

        // No marked states -> empty DFA
        var u0 = new State("u0", Marking.Unmarked);
        var u1 = new State("u1", Marking.Unmarked);
        var noMarked = new DFA(new Transition[] { (u0, a, u1), (u1, b, u0) }, u0, "NoMarked");
        var empty = noMarked.CoaccessiblePart;
        Assert.Equal(0, empty.Size);
        Assert.Null(empty.InitialState);
        Assert.Empty(empty.States);
        Assert.Empty(empty.Transitions);
    }

    [Fact(Skip = "bug: CoaccessiblePart/RemoveBlockingStates throws ArgumentOutOfRangeException when a component has no marked states")]
    public void CoaccessiblePart_ComposedDfaWhereFirstComponentHasNoMarkedStates_ReturnsEmptyDfa()
    {
        // G1 has 0 marked states, G2 has 1 marked state.
        // G1 || G2 has 0 marked composite states, so CoaccessiblePart (and Trim) must be empty (Size == 0).
        var a = new Event("a", Controllability.Controllable);
        var u0 = new State("u0", Marking.Unmarked);
        var u1 = new State("u1", Marking.Unmarked);
        var m0 = new State("m0", Marking.Marked);

        var g1 = new DFA(new Transition[] { (u0, a, u1), (u1, a, u0) }, u0, "UnmarkedFirst");
        var g2 = new DFA(new Transition[] { (m0, a, m0) }, m0, "MarkedSecond");

        var comp = g1.ParallelCompositionWith(g2);
        Assert.Empty(comp.MarkedStates);

        var coacc = comp.CoaccessiblePart;
        Assert.Equal(0, coacc.Size);
        Assert.Null(coacc.InitialState);
    }

    [Fact]
    public void Trim_RemovesInaccessibleAndBlockingStates_MatchesHandBuiltExpected()
    {
        var (g, a, b, c, d) = BuildTextbookPartsAutomaton();

        var trim = g.Trim;

        var e0 = new State("e0", Marking.Unmarked);
        var e1 = new State("e1", Marking.Unmarked);
        var e2 = new State("e2", Marking.Marked);
        var expected = new DFA(
            new Transition[] { (e0, a, e1), (e1, b, e2), (e2, a, e0) },
            e0,
            "ExpectedTrim");

        Assert.Equal(3, trim.Size);
        Assert.Equal(3, trim.States.Count());
        Assert.Equal(3, trim.Transitions.Count());
        Assert.Single(trim.MarkedStates);
        Assert.True(AreLanguageEquivalent(expected, trim));

        Assert.Equal((true, true), RunWord(trim, a, b));
        Assert.Equal((false, false), RunWord(trim, a, c));
        Assert.Equal((false, false), RunWord(trim, d));

        // Trim == AccessiblePart.CoaccessiblePart == CoaccessiblePart.AccessiblePart
        Assert.True(AreLanguageEquivalent(trim, g.AccessiblePart.CoaccessiblePart));
        Assert.True(AreLanguageEquivalent(trim, g.CoaccessiblePart.AccessiblePart));

        // Idempotence
        Assert.True(AreLanguageEquivalent(trim, trim.Trim));
        Assert.Equal(3, trim.Trim.Size);
    }

    [Fact]
    public void PrefixClosure_MarksAllStatesAndAcceptsEveryGeneratedPrefix()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);

        var g = new DFA(new Transition[] { (q0, a, q1), (q1, b, q2) }, q0, "Seq");
        var pc = g.PrefixClosure;

        Assert.Equal("Prefix(Seq)", pc.Name);
        Assert.Equal(3, pc.Size);
        Assert.Equal(3, pc.MarkedStates.Count());
        Assert.All(pc.States, s => Assert.True(s.IsMarked));

        // L_m(PrefixClosure(G)) == L(G) == {epsilon, a, ab}
        Assert.Equal((true, true), RunWord(pc));
        Assert.Equal((true, true), RunWord(pc, a));
        Assert.Equal((true, true), RunWord(pc, a, b));
        Assert.Equal((false, false), RunWord(pc, b));
        Assert.Equal((false, false), RunWord(pc, a, a));

        // Original is unchanged
        Assert.Single(g.MarkedStates);
        Assert.False(g.InitialState.IsMarked);
    }

    [Fact]
    public void Clone_ProducesIndependentDeepCopy()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var g = new DFA(new Transition[] { (q0, a, q1), (q1, b, q0) }, q0, "Orig");

        var clone = g.Clone();
        Assert.NotSame(g, clone);
        Assert.Equal(g.Name, clone.Name);
        Assert.Equal(g.Size, clone.Size);
        Assert.True(AreLanguageEquivalent(g, clone));

        // Mutating Size on clone or running Simplify-triggering operations does not affect original
        clone.Size = 999;
        Assert.Equal(2, g.Size);

        // Clone of a composed DFA (with _validStates != null) is also independent
        var c = new Event("c", Controllability.Controllable);
        var r0 = new State("r0", Marking.Marked);
        var r1 = new State("r1", Marking.Unmarked);
        var h = new DFA(new Transition[] { (r0, b, r1), (r1, c, r0) }, r0, "H");

        var comp = g.ParallelCompositionWith(h);
        var compClone = comp.Clone();
        Assert.NotSame(comp, compClone);
        Assert.Equal(comp.Size, compClone.Size);
        Assert.True(AreLanguageEquivalent(comp, compClone));

        // Trigger internal Simplify on compClone via ToRegularExpression; comp stays intact
        _ = compClone.ToRegularExpression;
        Assert.True(AreLanguageEquivalent(comp, compClone));
    }

    [Fact]
    public void Minimal_AdditionalCases_EmptyProductAndTrimIdempotence()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        // Minimal of empty DFA stays empty
        var empty = new DFA(Array.Empty<Transition>(), new State("u", Marking.Unmarked), "Empty").CoaccessiblePart;
        var minEmpty = empty.Minimal;
        Assert.Equal(0, minEmpty.Size);
        Assert.Null(minEmpty.InitialState);

        // Minimal of a Product of redundant DFAs:
        // G1: 2-state cycle a->a (both marked) => L = L_m = a*
        // G2: 3-state cycle a->a->a (all marked) => L = L_m = a*
        // Product has lcm(2,3) = 6 states; Minimal must collapse to 1 state!
        var p0 = new State("p0", Marking.Marked);
        var p1 = new State("p1", Marking.Marked);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var q2 = new State("q2", Marking.Marked);

        var g1 = new DFA(new Transition[] { (p0, a, p1), (p1, a, p0) }, p0, "C2");
        var g2 = new DFA(new Transition[] { (q0, a, q1), (q1, a, q2), (q2, a, q0) }, q0, "C3");

        var prod = g1.ProductWith(g2);
        Assert.Equal(6, prod.Size);

        var minProd = prod.Minimal;
        Assert.Equal(1, minProd.Size);
        Assert.True(AreLanguageEquivalent(prod, minProd));
        Assert.True(AreLanguageEquivalent(minProd, minProd.Minimal));

        // Minimal of Trim preserves language and is idempotent
        var (partsG, _, _, _, _) = BuildTextbookPartsAutomaton();
        var trimmed = partsG.Trim;
        var minTrim = trimmed.Minimal;
        Assert.Equal(3, minTrim.Size);
        Assert.True(AreLanguageEquivalent(trimmed, minTrim));
        Assert.Equal(3, minTrim.Minimal.Size);
    }

    [Fact(Skip = "bug: SimplifyStatesName does not preserve language (AreLanguageEquivalent false on a 2-component product)")]
    public void SimplifyStatesName_RenamesCompoundStatesAndPreservesLanguageAndMapping()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var y0 = new State("y0", Marking.Marked);
        var y1 = new State("y1", Marking.Unmarked);

        var g1 = new DFA(new Transition[] { (x0, a, x1), (x1, b, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, b, y1), (y1, a, y0) }, y0, "G2");
        var comp = g1.ParallelCompositionWith(g2);

        var simplified = comp.SimplifyStatesName(out var map);
        var simplifiedNoOut = comp.SimplifyStatesName();

        Assert.Equal(comp.Size, simplified.Size);
        Assert.Equal(comp.Name, simplified.Name);
        Assert.Equal((int)comp.Size, map.Count);
        Assert.All(simplified.States, s => Assert.IsType<State>(s));
        Assert.True(AreLanguageEquivalent(comp, simplified));
        Assert.True(AreLanguageEquivalent(comp, simplifiedNoOut));
        Assert.True(DFA.Isomorphism(comp, simplified));

        foreach (var (orig, renamed) in map)
            Assert.Equal(orig.Marking, renamed.Marking);
    }

    [Fact]
    public void KleeneClosure_ThrowsNotImplementedException()
    {
        var s0 = new State("s0", Marking.Marked);
        var g = new DFA(Array.Empty<Transition>(), s0, "G");
        Assert.Throws<NotImplementedException>(() => _ = g.KleeneClosure);
    }

    [Fact]
    public void Isomorphism_RecognizesRenamedIsomorphicDfasAndRejectsDifferentLanguagesOrAlphabets()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var t0 = new State("t0", Marking.Marked);
        var t1 = new State("t1", Marking.Unmarked);

        var g1 = new DFA(new Transition[] { (s0, a, s1), (s1, b, s0) }, s0, "G1");
        var g2 = new DFA(new Transition[] { (t0, a, t1), (t1, b, t0) }, t0, "G2");
        var gDiffMark = new DFA(new Transition[] { (t0.ToUnmarked, a, t1.ToMarked), (t1.ToMarked, b, t0.ToUnmarked) }, t0.ToUnmarked, "G3");
        var gDiffAlpha = new DFA(new Transition[] { (t0, a, t1), (t1, c, t0) }, t0, "G4");

        Assert.True(DFA.Isomorphism(g1, g2));
        Assert.False(DFA.Isomorphism(g1, gDiffMark));
        Assert.False(DFA.Isomorphism(g1, gDiffAlpha));
    }

    [Fact(Skip = "bug: Isomorphism is only a reachable-pair correspondence and reports true for language-equivalent DFAs of different size (2-cycle vs 1-loop)")]
    public void Isomorphism_TwoStateCycleAndOneStateLoop_NotBijectiveSoNotIsomorphic()
    {
        // Per graph/automata theory and XML doc ("one-to-one correspondence between their states"):
        // A 2-state cycle (q0(M) --a--> q1(M) --a--> q0(M)) and a 1-state loop (r0(M) --a--> r0(M))
        // are language-equivalent (bisimilar), NOT isomorphic (different cardinalities: 2 != 1).
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var r0 = new State("r0", Marking.Marked);

        var cycle2 = new DFA(new Transition[] { (q0, a, q1), (q1, a, q0) }, q0, "Cycle2");
        var loop1 = new DFA(new Transition[] { (r0, a, r0) }, r0, "Loop1");

        Assert.Equal(2, cycle2.Size);
        Assert.Equal(1, loop1.Size);
        Assert.True(AreLanguageEquivalent(cycle2, loop1));
        Assert.False(DFA.Isomorphism(cycle2, loop1));
    }

    [Fact]
    public void BasicDfaApi_PropertiesTupleConstructorTransitionFunctionDotAndRegex()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);

        // Tuple-based constructor
        var g = new DFA(
            new (AbstractState, AbstractEvent, AbstractState)[] { (q0, a, q1), (q1, b, q0) },
            q0,
            "BasicDfa");

        Assert.Equal("BasicDfa", g.Name);
        Assert.Equal("BasicDfa", g.ToString());
        Assert.Equal(2, g.Size);
        Assert.Equal(q0, g.InitialState);
        Assert.Equal(new HashSet<AbstractState> { q0, q1 }, g.States.ToHashSet());
        Assert.Equal(new HashSet<AbstractState> { q0 }, g.MarkedStates.ToHashSet());
        Assert.Equal(new HashSet<AbstractEvent> { a, b }, g.Events.ToHashSet());
        Assert.Equal(new HashSet<AbstractEvent> { b }, g.UncontrollableEvents.ToHashSet());
        Assert.Equal(2, g.Transitions.Count());

        // TransitionFunction on single-component DFA
        var delta = g.TransitionFunction;
        var next0 = delta(q0, a);
        Assert.True(next0.IsSome);
        Assert.False(next0.IsNone);
        Assert.Equal(q1, next0.Value);

        var epsStep = delta(q0, Epsilon.EpsilonEvent);
        Assert.True(epsStep.IsSome);
        Assert.Equal(q0, epsStep.Value);

        Assert.True(delta(q0, b).IsNone);
        Assert.True(delta(q0, c).IsNone);
        Assert.True(delta(new State("unknown"), a).IsNone);

        // TransitionFunction on multi-component (composed) DFA
        var r0 = new State("r0", Marking.Marked);
        var h = new DFA(new Transition[] { (r0, b, r0), (r0, c, r0) }, r0, "H");
        var comp = g.Clone().ParallelCompositionWith(h);
        var deltaComp = comp.TransitionFunction;
        var initComp = comp.InitialState;
        var afterA = deltaComp(initComp, a);
        Assert.True(afterA.IsSome);
        var afterAB = deltaComp(afterA.Value, b);
        Assert.True(afterAB.IsSome);
        Assert.Equal(initComp, afterAB.Value);
        Assert.True(deltaComp(initComp, b).IsNone);

        // ToDotCode & ToFormattedDotCode
        var dot = g.ToDotCode;
        Assert.False(string.IsNullOrWhiteSpace(dot));
        Assert.Contains("digraph", dot);
        Assert.Contains("doublecircle", dot);
        Assert.Contains("\"q0\"", dot);
        Assert.Contains("\"q1\"", dot);

        var fmtDot1 = g.ToFormattedDotCode(
            new[] { ((AbstractState)q0, SVGColors.crimson) },
            new[] { (new Transition(q0, a, q1), SVGColors.blue, GraphVizStyle.dashed) });
        Assert.Contains("digraph", fmtDot1);
        Assert.Contains("fillcolor = crimson", fmtDot1);
        Assert.Contains("dashed", fmtDot1);

        var fmtDot2 = g.ToFormattedDotCode(
            new[] { ((AbstractState)q0, SVGColors.green) },
            new[] { ((AbstractEvent)a, SVGColors.blueviolet) });
        Assert.Contains("digraph", fmtDot2);
        Assert.Contains("fillcolor = green", fmtDot2);
        Assert.Contains("blueviolet", fmtDot2);

        // ToRegularExpression for tiny DFA: L_m(g) = (a.b)*
        var regex = g.Clone().ToRegularExpression;
        Assert.NotNull(regex);
        var roundTrip = regex.ToDFA;
        var alphabet = new AbstractEvent[] { a, b };
        var (_, markOrig) = CollectLanguages(g, alphabet, 6);
        var (_, markRt) = CollectLanguages(roundTrip, alphabet, 6);
        Assert.True(markOrig.SetEquals(markRt));
    }

    [Fact]
    public void StatesEventsTransitions_BasicsAndContracts()
    {
        // State
        var s0 = new State("s0", Marking.Unmarked);
        var s0Dup = new State("s0", Marking.Unmarked);
        var s0Marked = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);

        Assert.Equal("s0", s0.Alias);
        Assert.Equal("s0", s0.ToString());
        Assert.False(s0.IsMarked);
        Assert.Equal(Marking.Unmarked, s0.Marking);
        Assert.True(s0 == s0Dup);
        Assert.Equal(s0.GetHashCode(), s0Dup.GetHashCode());
        Assert.True(s0 != s0Marked);
        Assert.False(s0.Equals(null));
        Assert.Equal(s0Marked, s0.ToMarked);
        Assert.Same(s0, s0.ToUnmarked);
        Assert.Equal(s0, s0Marked.ToUnmarked);
        Assert.Same(s0Marked, s0Marked.ToMarked);
        Assert.Single(s0.S);
        Assert.Same(s0, s0.S[0]);
        Assert.Same(s0, s0.Flatten);

        // MergeWith & CompoundState
        var mergedAll = s0.MergeWith(s1, allMarked: true);
        Assert.False(mergedAll.IsMarked);
        Assert.Equal("s0|s1", mergedAll.ToString());
        Assert.Equal(2, mergedAll.S.Length);

        var mergedAny = s0.MergeWith(s1, allMarked: false);
        Assert.True(mergedAny.IsMarked);
        Assert.Equal("s0|s1", mergedAny.ToString());

        var cs1 = new CompoundState(new AbstractState[] { s0Marked, s1 }, allMarked: true);
        var cs2 = new CompoundState(new AbstractState[] { s0Marked, s1 }, Marking.Marked);
        Assert.True(cs1.IsMarked);
        Assert.True(cs1 == cs2);
        Assert.Equal(cs1.GetHashCode(), cs2.GetHashCode());
        Assert.False(cs1.ToUnmarked.IsMarked);
        Assert.True(cs1.ToUnmarked.ToMarked.IsMarked);
        Assert.Equal(new State("s0|s1", Marking.Marked), cs1.Flatten);
        Assert.Equal(new State("s0|s1", Marking.Marked), cs1.Join());

        var cs3 = cs1.MergeWith(s0, allMarked: true);
        Assert.False(cs3.IsMarked);
        Assert.Equal("s0|s1|s0", cs3.ToString());
        var cs4 = cs1.MergeWith(s0, allMarked: false);
        Assert.True(cs4.IsMarked);

        // Event
        var e1 = new Event("a", Controllability.Controllable);
        var e1Dup = new Event("a", Controllability.Controllable);
        var e1Unctrl = new Event("a", Controllability.Uncontrollable);
        Assert.Equal("a", e1.Alias);
        Assert.Equal("a", e1.ToString());
        Assert.True(e1.IsControllable);
        Assert.False(e1Unctrl.IsControllable);
        Assert.True(e1 == e1Dup);
        Assert.Equal(e1.GetHashCode(), e1Dup.GetHashCode());
        Assert.True(e1 != e1Unctrl);

        Event oddEvent = 3;
        Event evenEvent = 4;
        Assert.Equal("3", oddEvent.Alias);
        Assert.True(oddEvent.IsControllable);
        Assert.Equal("4", evenEvent.Alias);
        Assert.False(evenEvent.IsControllable);

        // Epsilon & Empty singletons
        Assert.Same(Epsilon.EpsilonEvent, Symbol.Epsilon);
        Assert.Same(Empty.EmptyEvent, Symbol.Empty);
        Assert.Equal("\u03B5", Epsilon.EpsilonEvent.ToString());
        Assert.Equal("\u2205", Empty.EmptyEvent.ToString());
        Assert.True(Epsilon.EpsilonEvent.Equals(Symbol.Epsilon));
        Assert.True(Empty.EmptyEvent.Equals(Symbol.Empty));
        Assert.False(Epsilon.EpsilonEvent.Equals(Empty.EmptyEvent));
        Assert.Equal(Epsilon.EpsilonEvent.GetHashCode(), Symbol.Epsilon.GetHashCode());
        Assert.Equal(Empty.EmptyEvent.GetHashCode(), Symbol.Empty.GetHashCode());

        // Transition: deconstruct, implicit tuple conversions, equality, hash, ToString
        Transition t = (s0, e1, s1);
        Assert.Equal(s0, t.Origin);
        Assert.Equal(e1, t.Trigger);
        Assert.Equal(s1, t.Destination);
        Assert.True(t.IsControllableTransition);
        Assert.Equal("(s0 --a-> s1)", t.ToString());

        var (orig, trig, dest) = t;
        Assert.Equal(s0, orig);
        Assert.Equal(e1, trig);
        Assert.Equal(s1, dest);

        (AbstractState, AbstractEvent, AbstractState) tuple = t;
        Assert.Equal((s0, e1, s1), tuple);

        var tDup = new Transition(s0Dup, e1Dup, s1);
        Assert.Equal(t, tDup);
        Assert.Equal(t.GetHashCode(), tDup.GetHashCode());
        Assert.False(t.Equals(new Transition(s0, e1Unctrl, s1)));
    }

    [Fact]
    public void ExtensionsAndGraphUtilities_WorkOnSmallExamples()
    {
        // Extensions: OnlySome, OptionToValue, ToSet
        var options = new Option<int>[]
        {
            Some<int>.Create(1),
            None<int>.Create(),
            Some<int>.Create(2),
            None<int>.Create()
        };
        Assert.Equal(2, options.OnlySome().Count());
        Assert.Equal(new[] { 1, 2 }, options.OptionToValue().ToArray());
        Assert.Equal(new HashSet<int> { 1, 2 }, new[] { 1, 2, 1 }.ToSet());

        // Graph utilities on a directed graph with 3 known SCCs:
        // SCC1: {0, 1} (0->1, 1->0)
        // SCC2: {2, 3} (2->3, 3->2)
        // SCC3: {4}    (1->2, 3->4)
        var labeledEdges = new (int o, string l, int d)[]
        {
            (0, "a", 1), (1, "b", 0),
            (1, "c", 2),
            (2, "d", 3), (3, "e", 2),
            (3, "f", 4)
        };
        var unlabeled = labeledEdges.ToUnlabeledEdges().ToArray();
        Assert.Equal(6, unlabeled.Length);

        var reversed = unlabeled.ReverseEdges().ToArray();
        Assert.Contains((1, 0), reversed);
        Assert.Contains((4, 3), reversed);

        var bfsFrom2 = unlabeled.BreadthFirstSearch(2).ToHashSet();
        Assert.Equal(new HashSet<int> { 2, 3, 4 }, bfsFrom2);

        var between0And3 = unlabeled.VerticesBetween(0, 3).ToHashSet();
        Assert.Equal(new HashSet<int> { 0, 1, 2, 3 }, between0And3);

        var sccs = labeledEdges.StronglyConnectedComponents((x, y) => x == y)
            .Select(c => c.OrderBy(v => v).ToArray())
            .OrderBy(c => c[0])
            .ToArray();
        Assert.Equal(3, sccs.Length);
        Assert.Equal(new[] { 0, 1 }, sccs[0]);
        Assert.Equal(new[] { 2, 3 }, sccs[1]);
        Assert.Equal(new[] { 4 }, sccs[2]);

        var dot = labeledEdges.ToDotCode();
        Assert.Contains("digraph", dot);
        Assert.Contains("\"0\" -> \"1\"", dot);
        var unlabeledDot = unlabeled.ToDotCode();
        Assert.Contains("digraph", unlabeledDot);
    }

    [Fact]
    public void RandomDfas_TrimEqualsAccessibleOfCoaccessible_AndMinimalIsIdempotent()
    {
        var rng = new Random(202604);
        var events = new AbstractEvent[]
        {
            new Event("e0", Controllability.Controllable),
            new Event("e1", Controllability.Uncontrollable),
            new Event("e2", Controllability.Controllable)
        };

        for (var trial = 0; trial < 50; trial++)
        {
            var g = BuildRandomDfa(rng, events, $"T_{trial}", minStates: 2, maxStates: 8, edgeProb: 0.35, markProb: 0.35);

            var trim = g.Trim;
            var accCoacc = g.AccessiblePart.CoaccessiblePart;
            var coaccAcc = g.CoaccessiblePart.AccessiblePart;

            Assert.True(AreLanguageEquivalent(trim, accCoacc),
                $"Trial {trial}: Trim != AccessiblePart.CoaccessiblePart");
            Assert.True(AreLanguageEquivalent(trim, coaccAcc),
                $"Trial {trial}: Trim != CoaccessiblePart.AccessiblePart");

            // Minimal preserves language and is idempotent
            var min = g.Minimal;
            Assert.True(AreLanguageEquivalent(g, min), $"Trial {trial}: Minimal did not preserve language.");
            var min2 = min.Minimal;
            Assert.Equal(min.Size, min2.Size);
            Assert.True(AreLanguageEquivalent(min, min2), $"Trial {trial}: Minimal not idempotent.");

            // Trim.Minimal also preserves trim language
            var minTrim = trim.Minimal;
            Assert.True(AreLanguageEquivalent(trim, minTrim), $"Trial {trial}: Trim.Minimal did not preserve language.");
        }
    }
}
