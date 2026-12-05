using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Regression tests for the composition-area bugs listed in KNOWN_BUGS.md
/// (Product semantics, CoaccessiblePart with an unmarked component, Isomorphism,
/// SimplifyStatesName alphabet preservation, Symbol.Empty.ToDFA).
/// </summary>
[Trait("Area", "CompositionFixes")]
public class CompositionFixTests
{
    private static readonly AbstractEvent[] Pool =
    {
        new Event("a", Controllability.Controllable),
        new Event("b", Controllability.Uncontrollable),
        new Event("c", Controllability.Controllable),
        new Event("d", Controllability.Uncontrollable),
    };

    // ---------------------------------------------------------------- Product

    [Fact]
    public void Product_RandomDifferentAlphabets_MatchesLanguageIntersectionOracle()
    {
        var rng = new Random(202701);
        for (var trial = 0; trial < 60; trial++)
        {
            var pool1 = Pool.Where(_ => rng.NextDouble() < 0.7).ToArray();
            var pool2 = Pool.Where(_ => rng.NextDouble() < 0.7).ToArray();
            if (pool1.Length == 0) pool1 = new[] { Pool[0] };
            if (pool2.Length == 0) pool2 = new[] { Pool[1] };
            var g1 = BuildRandomDfa(rng, pool1, $"A{trial}", 1, 4, 0.5, 0.5);
            var g2 = BuildRandomDfa(rng, pool2, $"B{trial}", 1, 4, 0.5, 0.5);

            var prod = DFA.Product(g1, g2);

            foreach (var w in EnumerateWords(Pool, 4))
            {
                var r1 = RunWord(g1, w);
                var r2 = RunWord(g2, w);
                var expected = (r1.defined && r2.defined, r1.marked && r2.marked);
                Assert.True(expected == RunWord(prod, w),
                    $"trial {trial}, word '{WordKey(w)}': expected {expected}, got {RunWord(prod, w)}");
            }
        }
    }

    [Fact]
    public void Product_DisjointAlphabets_OnlyEmptyWordSurvives()
    {
        var a = Pool[0];
        var b = Pool[1];
        var x = new State("x", Marking.Marked);
        var y = new State("y", Marking.Marked);
        var g1 = new DFA(new Transition[] { (x, a, x) }, x, "G1");
        var g2 = new DFA(new Transition[] { (y, b, y) }, y, "G2");

        var prod = g1.ProductWith(g2);

        Assert.Equal(1, prod.Size);
        Assert.Empty(prod.Transitions);
        Assert.Equal((true, true), RunWord(prod));
        Assert.Equal((false, false), RunWord(prod, a));
        Assert.Equal((false, false), RunWord(prod, b));
    }

    [Fact]
    public void Product_DoesNotMutateInputs_AndSingleElementReturnsFreshInstance()
    {
        var a = Pool[0];
        var c = Pool[2];
        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var g = new DFA(new Transition[] { (x0, a, x1), (x1, c, x0) }, x0, "G");

        var before = g.Transitions.Select(t => t.ToString()).OrderBy(s => s).ToArray();
        var single = DFA.Product(new[] { g });
        var viaWith = g.ProductWith(Array.Empty<DFA>());

        Assert.NotSame(g, single);
        Assert.NotSame(g, viaWith);
        Assert.True(AreLanguageEquivalent(g, single));
        Assert.True(AreLanguageEquivalent(g, viaWith));
        Assert.Equal(before, g.Transitions.Select(t => t.ToString()).OrderBy(s => s).ToArray());
        Assert.Equal(2, g.Size);

        // inputs reusable afterwards
        var h = new DFA(new Transition[] { (new State("y", Marking.Marked), a, new State("y", Marking.Marked)) },
            new State("y", Marking.Marked), "H");
        _ = g.ProductWith(h);
        Assert.Equal(before, g.Transitions.Select(t => t.ToString()).OrderBy(s => s).ToArray());
        Assert.True(AreLanguageEquivalent(g, g.ParallelCompositionWith(new DFA(Array.Empty<Transition>(), new State("id", Marking.Marked), "Id"))));
    }

    [Fact]
    public void Product_WithParallelCompositionInput_FlattensItAsOneComponent()
    {
        // (G1 || G2) x G3 : G1||G2 is a lazily composed automaton whose private events behave as self-loops
        // *inside* the composition; the product with G3 must then keep only events enabled in both.
        var a = Pool[0];
        var b = Pool[1];
        var c = Pool[2];
        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var t0 = new State("t0", Marking.Marked);
        var u0 = new State("u0", Marking.Marked);
        var u1 = new State("u1", Marking.Unmarked);

        var g1 = new DFA(new Transition[] { (s0, a, s1), (s1, c, s0) }, s0, "G1");      // {a,c}
        var g2 = new DFA(new Transition[] { (t0, b, t0), (t0, c, t0) }, t0, "G2");      // {b,c}
        var g3 = new DFA(new Transition[] { (u0, a, u1), (u1, b, u0), (u0, c, u0) }, u0, "G3");

        var par = g1.ParallelCompositionWith(g2);           // alphabet {a,b,c}
        var prod = par.ProductWith(g3);                     // must equal par ∩ g3

        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b, c }, 5))
        {
            var r1 = RunWord(par, w);
            var r3 = RunWord(g3, w);
            Assert.Equal((r1.defined && r3.defined, r1.marked && r3.marked), RunWord(prod, w));
        }
    }

    [Fact]
    public void Product_ThenSimplifyAndTrim_StillIntersection()
    {
        var a = Pool[0];
        var c = Pool[2];
        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var y0 = new State("y0", Marking.Marked);
        var g1 = new DFA(new Transition[] { (x0, a, x1), (x1, c, x0), (x0, c, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, c, y0) }, y0, "G2");
        var prod = g1.ProductWith(g2);
        var simplified = prod.SimplifyStatesName();
        Assert.True(AreLanguageEquivalent(prod, simplified));
        Assert.Equal((false, false), RunWord(simplified, a));
        Assert.Equal((true, true), RunWord(simplified, c, c));
        Assert.True(AreLanguageEquivalent(prod, prod.Trim));
    }

    // ------------------------------------------------------ CoaccessiblePart

    [Fact]
    public void CoaccessiblePart_AnyComponentWithoutMarkedStates_IsEmptyForAllPositions()
    {
        var a = Pool[0];
        var m = new State("m", Marking.Marked);
        var u0 = new State("u0", Marking.Unmarked);
        var u1 = new State("u1", Marking.Unmarked);
        DFA Marked() => new DFA(new Transition[] { (m, a, m) }, m, "M");
        DFA Unmarked() => new DFA(new Transition[] { (u0, a, u1), (u1, a, u0) }, u0, "U");

        foreach (var comp in new[]
                 {
                     Unmarked().ParallelCompositionWith(Marked()),
                     Marked().ParallelCompositionWith(Unmarked()),
                     Marked().ParallelCompositionWith(Unmarked(), false),
                     Marked().ParallelCompositionWith(Marked()).ParallelCompositionWith(Unmarked(), false),
                     Marked().ParallelCompositionWith(Unmarked(), false).ParallelCompositionWith(Marked(), false),
                 })
        {
            var coacc = comp.CoaccessiblePart;
            Assert.Equal(0, coacc.Size);
            Assert.Null(coacc.InitialState);
            Assert.Empty(coacc.States);
            Assert.Empty(coacc.Transitions);
            var trim = comp.Trim;
            Assert.Equal(0, trim.Size);
            Assert.Empty(trim.States);
        }
    }

    [Fact]
    public void CoaccessiblePart_AllComponentsHaveMarked_Unchanged()
    {
        var a = Pool[0];
        var b = Pool[1];
        var p0 = new State("p0", Marking.Marked);
        var p1 = new State("p1", Marking.Unmarked);
        var q0 = new State("q0", Marking.Marked);
        var g1 = new DFA(new Transition[] { (p0, a, p1), (p1, a, p0) }, p0, "G1");
        var g2 = new DFA(new Transition[] { (q0, a, q0), (q0, b, q0) }, q0, "G2");
        var comp = g1.ParallelCompositionWith(g2, false);
        var coacc = comp.CoaccessiblePart;
        Assert.True(AreLanguageEquivalent(comp.AccessiblePart, coacc.AccessiblePart));
        Assert.True(coacc.Size > 0);
    }

    [Fact]
    public void CoaccessiblePart_UnmarkedComponentOfSupervisorSynthesis_DoesNotThrow()
    {
        // A specification with no marked state: the synthesized supremal nonblocking supervisor is empty.
        var a = Pool[0];
        var m = new State("m", Marking.Marked);
        var s0 = new State("s0", Marking.Unmarked);
        var plant = new DFA(new Transition[] { (m, a, m) }, m, "P");
        var spec = new DFA(new Transition[] { (s0, a, s0) }, s0, "E");
        var ex = Record.Exception(() => DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }));
        Assert.Null(ex);
    }

    // ------------------------------------------------------------ Isomorphism

    private static DFA Relabel(DFA g, Random rng, string prefix)
    {
        var states = g.States.ToList();
        var perm = Enumerable.Range(0, states.Count).OrderBy(_ => rng.Next()).ToArray();
        var map = new Dictionary<AbstractState, AbstractState>();
        for (var i = 0; i < states.Count; i++)
            map[states[i]] = new State($"{prefix}{perm[i]}", states[i].Marking);
        return new DFA(g.Transitions.Select(t => new Transition(map[t.Origin], t.Trigger, map[t.Destination])),
            map[g.InitialState!], g.Name + "'");
    }

    /// <summary>Brute-force oracle: try all bijections of the states fixing the initial state.</summary>
    private static bool BruteForceIsomorphic(DFA g, DFA h)
    {
        var sg = g.States.ToList();
        var sh = h.States.ToList();
        if (sg.Count != sh.Count) return false;
        if (!g.Events.ToHashSet().SetEquals(h.Events)) return false;
        var tg = g.Transitions.ToList();
        var th = h.Transitions.ToList();
        if (tg.Count != th.Count) return false;
        var hSet = th.Select(t => (t.Origin, t.Trigger, t.Destination)).ToHashSet();

        bool Try(int i, Dictionary<AbstractState, AbstractState> f, HashSet<AbstractState> used)
        {
            if (i == sg.Count)
                return tg.All(t => hSet.Contains((f[t.Origin], t.Trigger, f[t.Destination])));
            var q = sg[i];
            foreach (var r in sh)
            {
                if (used.Contains(r) || q.IsMarked != r.IsMarked) continue;
                var isInitG = q.Equals(g.InitialState);
                var isInitH = r.Equals(h.InitialState);
                if (isInitG != isInitH) continue;
                f[q] = r; used.Add(r);
                if (Try(i + 1, f, used)) return true;
                f.Remove(q); used.Remove(r);
            }
            return false;
        }

        return Try(0, new Dictionary<AbstractState, AbstractState>(), new HashSet<AbstractState>());
    }

    private static DFA Mutate(DFA g, Random rng)
    {
        var trans = g.Transitions.ToList();
        var states = g.States.ToList();
        switch (rng.Next(3))
        {
            case 0 when trans.Count > 0: // redirect one transition
            {
                var i = rng.Next(trans.Count);
                var d = states[rng.Next(states.Count)];
                trans[i] = new Transition(trans[i].Origin, trans[i].Trigger, d);
                return new DFA(trans, g.InitialState!, g.Name);
            }
            case 1: // flip one marking
            {
                var q = states[rng.Next(states.Count)];
                var nq = q.IsMarked ? q.ToUnmarked : q.ToMarked;
                AbstractState Map(AbstractState s) => s.Equals(q) ? nq : s;
                return new DFA(trans.Select(t => new Transition(Map(t.Origin), t.Trigger, Map(t.Destination))),
                    Map(g.InitialState!), g.Name);
            }
            default: // drop one transition
                if (trans.Count > 0)
                    trans.RemoveAt(rng.Next(trans.Count));
                return new DFA(trans, g.InitialState!, g.Name);
        }
    }

    [Fact]
    public void Isomorphism_RandomRelabelings_ArePositive_AndRandomMutationsAgreeWithBruteForce()
    {
        var rng = new Random(202702);
        var pool = Pool.Take(3).ToArray();
        var positives = 0;
        var negatives = 0;
        for (var trial = 0; trial < 120; trial++)
        {
            var g = BuildRandomDfa(rng, pool, $"G{trial}", 1, 5, 0.5, 0.5);
            var h = Relabel(g, rng, "r");
            Assert.True(DFA.Isomorphism(g, h), $"trial {trial}: relabelled copy must be isomorphic");
            Assert.True(DFA.Isomorphism(h, g), $"trial {trial}: symmetry");
            Assert.True(DFA.Isomorphism(g, g), $"trial {trial}: reflexivity");

            var m = Relabel(Mutate(g, rng), rng, "m");
            var expected = BruteForceIsomorphic(g, m);
            Assert.Equal(expected, DFA.Isomorphism(g, m));
            Assert.Equal(expected, DFA.Isomorphism(m, g));
            if (expected) positives++; else negatives++;
        }
        Assert.True(negatives > 20, $"too few negative cases: {negatives}");
        Assert.True(positives + negatives == 120);
    }

    [Fact]
    public void Isomorphism_RandomIndependentPairs_AgreeWithBruteForce()
    {
        var rng = new Random(202703);
        var pool = Pool.Take(2).ToArray();
        for (var trial = 0; trial < 150; trial++)
        {
            var g = BuildRandomDfa(rng, pool, $"X{trial}", 1, 4, 0.6, 0.5);
            var h = BuildRandomDfa(rng, pool, $"Y{trial}", 1, 4, 0.6, 0.5);
            Assert.Equal(BruteForceIsomorphic(g, h), DFA.Isomorphism(g, h));
        }
    }

    [Fact]
    public void Isomorphism_CycleVsLoop_BisimilarButNotIsomorphic_AndMinimalIsIsomorphic()
    {
        var a = Pool[0];
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var r0 = new State("r0", Marking.Marked);
        var cycle2 = new DFA(new Transition[] { (q0, a, q1), (q1, a, q0) }, q0, "C2");
        var loop1 = new DFA(new Transition[] { (r0, a, r0) }, r0, "L1");
        Assert.False(DFA.Isomorphism(cycle2, loop1));
        Assert.False(DFA.Isomorphism(loop1, cycle2));
        Assert.True(DFA.Isomorphism(cycle2.Minimal, loop1));
    }

    [Fact]
    public void Isomorphism_InitialStateMatters()
    {
        // Same transition graph, different initial state => not isomorphic when the roles differ.
        var a = Pool[0];
        var b = Pool[1];
        var x = new State("x", Marking.Marked);
        var y = new State("y", Marking.Unmarked);
        var g = new DFA(new Transition[] { (x, a, y), (y, b, y) }, x, "G");
        var h = new DFA(new Transition[] { (x, a, y), (y, b, y) }, y, "H");
        Assert.False(DFA.Isomorphism(g, h));
    }

    [Fact]
    public void Isomorphism_UnreachableStates_AreMatchedStructurally()
    {
        var a = Pool[0];
        var b = Pool[1];
        State S(string n, bool m = false) => new(n, m ? Marking.Marked : Marking.Unmarked);

        var i1 = S("i", true); var u1 = S("u"); var v1 = S("v", true);
        var g = new DFA(new Transition[] { (i1, a, i1), (u1, a, v1), (v1, b, v1) }, i1, "G");

        var i2 = S("I", true); var u2 = S("U"); var v2 = S("V", true);
        var hSame = new DFA(new Transition[] { (i2, a, i2), (u2, a, v2), (v2, b, v2) }, i2, "H");
        var hDifferent = new DFA(new Transition[] { (i2, a, i2), (u2, a, v2), (v2, b, u2) }, i2, "H2");
        var hNoUnreach = new DFA(new Transition[] { (i2, a, i2), (i2, b, i2) }, i2, "H3");

        Assert.True(DFA.Isomorphism(g, hSame));
        Assert.False(DFA.Isomorphism(g, hDifferent));
        Assert.False(DFA.Isomorphism(g, hNoUnreach));
    }

    [Fact]
    public void Isomorphism_EmptyAutomata()
    {
        var a = Pool[0];
        var x = new State("x", Marking.Marked);
        var g = new DFA(new Transition[] { (x, a, x) }, x, "G");
        var emptyA = new DFA(Array.Empty<Transition>(), new State("u", Marking.Unmarked), "E1").CoaccessiblePart;
        var emptyB = new DFA(Array.Empty<Transition>(), new State("w", Marking.Unmarked), "E2").CoaccessiblePart;
        Assert.Equal(0, emptyA.Size);
        Assert.True(DFA.Isomorphism(emptyA, emptyB));
        Assert.False(DFA.Isomorphism(emptyA, g));
        Assert.False(DFA.Isomorphism(g, emptyA));
    }

    // ------------------------------------------------------ SimplifyStatesName

    [Fact]
    public void SimplifyStatesName_PreservesAlphabetEvenWhenSomeEventsLabelNoTransition()
    {
        var a = Pool[0];
        var b = Pool[1];
        var x0 = new State("x0", Marking.Marked);
        var x1 = new State("x1", Marking.Unmarked);
        var y0 = new State("y0", Marking.Marked);
        var y1 = new State("y1", Marking.Unmarked);
        var g1 = new DFA(new Transition[] { (x0, a, x1), (x1, b, x0) }, x0, "G1");
        var g2 = new DFA(new Transition[] { (y0, b, y1), (y1, a, y0) }, y0, "G2");
        var comp = g1.ParallelCompositionWith(g2);          // no transitions, alphabet {a,b}

        var simplified = comp.SimplifyStatesName(out var map);

        Assert.True(comp.Events.ToHashSet().SetEquals(simplified.Events));
        Assert.Equal(comp.InitialState!.Marking, simplified.InitialState!.Marking);
        Assert.Equal(map[comp.InitialState!], simplified.InitialState);

        // The semantic consequence: composing with a third automaton must give the same language.
        var z0 = new State("z0", Marking.Marked);
        var g3 = new DFA(new Transition[] { (z0, a, z0), (z0, b, z0) }, z0, "G3");
        Assert.True(AreLanguageEquivalent(comp.ParallelCompositionWith(g3), simplified.ParallelCompositionWith(g3)));
        Assert.Equal((false, false), RunWord(simplified.ParallelCompositionWith(g3), a));
    }

    [Fact]
    public void SimplifyStatesName_RandomCompositions_PreserveLanguageAlphabetNamesAndMap()
    {
        var rng = new Random(202704);
        for (var trial = 0; trial < 50; trial++)
        {
            var pool1 = Pool.Where(_ => rng.NextDouble() < 0.7).DefaultIfEmpty(Pool[0]).ToArray();
            var pool2 = Pool.Where(_ => rng.NextDouble() < 0.7).DefaultIfEmpty(Pool[1]).ToArray();
            var g1 = BuildRandomDfa(rng, pool1, $"A{trial}_", 1, 4, 0.5, 0.5);
            var g2 = BuildRandomDfa(rng, pool2, $"B{trial}_", 1, 4, 0.5, 0.5);
            var comp = g1.ParallelCompositionWith(g2);
            var namesBefore = comp.States.Select(s => s.ToString()).OrderBy(s => s).ToArray();

            var simplified = comp.SimplifyStatesName(out var map);

            Assert.True(AreLanguageEquivalent(comp, simplified), $"trial {trial}");
            Assert.True(comp.Events.ToHashSet().SetEquals(simplified.Events), $"trial {trial}: alphabet");
            Assert.Equal(comp.Size, simplified.Size);
            Assert.Equal((int)comp.Size, map.Count);
            Assert.Equal(map.Count, map.Values.Distinct().Count());
            Assert.True(DFA.Isomorphism(comp, simplified), $"trial {trial}: isomorphic");
            Assert.Equal(comp.Name, simplified.Name);
            Assert.All(map, kv => Assert.Equal(kv.Key.Marking, kv.Value.Marking));
            Assert.Equal(map[comp.InitialState!], simplified.InitialState);
            // original untouched
            Assert.Equal(namesBefore, comp.States.Select(s => s.ToString()).OrderBy(s => s).ToArray());
            // transitions map consistently through the returned map
            var mapped = comp.Transitions.Select(t => (map[t.Origin].ToString(), t.Trigger, map[t.Destination].ToString()))
                .OrderBy(t => t.Item1).ThenBy(t => t.Item2.ToString()).ToArray();
            var actual = simplified.Transitions.Select(t => (t.Origin.ToString(), t.Trigger, t.Destination.ToString()))
                .OrderBy(t => t.Item1).ThenBy(t => t.Item2.ToString()).ToArray();
            Assert.Equal(mapped, actual);
        }
    }

    // ---------------------------------------------------------- Symbol.Empty

    [Fact]
    public void Regex_EmptySymbol_ToDfaHasSingleUnmarkedStateNoTransitionsNoEvents()
    {
        var dfa = Symbol.Empty.ToDFA;
        Assert.Equal(1, dfa.Size);
        Assert.Empty(dfa.Events);
        Assert.Empty(dfa.Transitions);
        Assert.False(dfa.InitialState!.IsMarked);
        Assert.Equal((true, false), RunWord(dfa));
    }

    [Fact]
    public void Regex_EmptyInsideOperators_HasTextbookLanguage()
    {
        var a = (Symbol)Pool[0];
        var ev = Pool[0];
        var empty = Symbol.Empty;

        // a . ∅ = ∅ . a = ∅
        foreach (var rx in new RegularExpression[] { a * empty, empty * a })
        {
            var d = rx.ToDFA;
            Assert.DoesNotContain(Empty.EmptyEvent, d.Events);
            foreach (var w in EnumerateWords(new[] { ev }, 3))
                Assert.False(RunWord(d, w).marked, $"{rx} accepted '{WordKey(w)}'");
        }

        // a + ∅ = a
        var u = (a + empty).ToDFA;
        Assert.DoesNotContain(Empty.EmptyEvent, u.Events);
        Assert.True(AreLanguageEquivalent(a.ToDFA, u));

        // ∅* = ε
        var star = empty.Kleene.ToDFA;
        Assert.True(RunWord(star).marked);
        Assert.False(RunWord(star, ev).marked);
        Assert.DoesNotContain(Empty.EmptyEvent, star.Events);

        // (a + ∅)* = a*
        Assert.True(AreLanguageEquivalent(a.Kleene.ToDFA, (a + empty).Kleene.ToDFA));
    }
}
