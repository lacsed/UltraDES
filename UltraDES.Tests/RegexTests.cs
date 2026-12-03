using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Regex")]
public class RegexTests
{
    [Fact]
    public void RegularExpressions_ConstructionOperatorsToStringEqualsAndHashCode()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        // Implicit char -> Symbol
        Symbol symA = 'a';
        Assert.Equal(a, symA);
        Assert.Equal("a", symA.ToString());

        // Concatenation, Union, KleeneStar via constructors and operators
        var concat1 = a * b;
        var concat2 = new Concatenation(a, b);
        var concatRev = b * a;

        Assert.Equal("a.b", concat1.ToString());
        Assert.True(concat1 == concat2);
        Assert.Equal(concat1.GetHashCode(), concat2.GetHashCode());
        Assert.True(concat1 != concatRev);
        Assert.False(concat1.Equals(null));

        var union1 = a + b;
        var union2 = new Union(b, a); // Union equality is commutative
        var unionOther = a + c;

        Assert.Equal("(a + b)", union1.ToString());
        Assert.True(union1 == union2);
        Assert.Equal(union1.GetHashCode(), union2.GetHashCode());
        Assert.True(union1 != unionOther);
        Assert.False(union1.Equals(concat1));

        var star1 = a.Kleene;
        var star2 = new KleeneStar(a);
        var starOther = b.Kleene;

        Assert.Equal("(a)*", star1.ToString());
        Assert.True(star1 == star2);
        Assert.Equal(star1.GetHashCode(), star2.GetHashCode());
        Assert.True(star1 != starOther);
        Assert.False(star1.Equals(a));

        // Null comparisons on operator == / !=
        RegularExpression? nullRx = null;
        Assert.True(nullRx == null);
        Assert.False(nullRx != null);
        Assert.False(a == nullRx);
        Assert.True(a != nullRx);
    }

    [Fact]
    public void StepSimplifyAndSimplify_ApplyAllAlgebraicRules()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        // Symbol StepSimplify is identity
        Assert.Same(a, a.StepSimplify);
        Assert.Same(Symbol.Epsilon, Symbol.Epsilon.StepSimplify);
        Assert.Same(Symbol.Empty, Symbol.Empty.StepSimplify);

        // Union rules
        Assert.Equal(a, (a + a).StepSimplify);
        Assert.Equal(a, (Symbol.Empty + a).StepSimplify);
        Assert.Equal(a, (a + Symbol.Empty).StepSimplify);
        Assert.Equal(a + (b + c), ((a + b) + c).StepSimplify);

        // Concatenation rules
        Assert.Equal(a, (Symbol.Epsilon * a).StepSimplify);
        Assert.Equal(a, (a * Symbol.Epsilon).StepSimplify);
        Assert.Equal(Symbol.Empty, (Symbol.Empty * a).StepSimplify);
        Assert.Equal(Symbol.Empty, (a * Symbol.Empty).StepSimplify);
        Assert.Equal(a * (b * c), ((a * b) * c).StepSimplify);

        // KleeneStar rules
        Assert.Equal(Symbol.Epsilon, Symbol.Empty.Kleene.StepSimplify);
        Assert.Equal(Symbol.Epsilon, Symbol.Epsilon.Kleene.StepSimplify);
        Assert.Equal(a.Kleene, (Symbol.Epsilon * a).Kleene.StepSimplify);

        // Multi-step Simplify
        var messy = ((Symbol.Empty + a) * Symbol.Epsilon) + (b * Symbol.Empty) + (Symbol.Empty.Kleene * a);
        Assert.Equal(a, messy.Simplify);
    }

    [Fact]
    public void RegexProjection_ReplacesUnobservableEventsWithEpsilonAndMatchesDfaProjection()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var u = new Event("u", Controllability.Uncontrollable);
        var unobs = new HashSet<AbstractEvent> { u };

        // Symbol projection
        Assert.Equal(Symbol.Epsilon, u.Projection(unobs));
        Assert.Equal(a, a.Projection(unobs));

        // Structural projection + simplification: ((a.u) + (u.b)) -> (a + b)
        var rx = (a * u) + (u * b);
        var projRx = rx.Projection(unobs).Simplify;
        Assert.Equal(a + b, projRx);

        // KleeneStar projection: (u.a)* -> a*
        var starRx = (u * a).Kleene;
        Assert.Equal(a.Kleene, starRx.Projection(unobs).Simplify);

        // Compare regex projection -> ToDFA vs ToDFA -> DFA.Projection on a non-trivial regex
        var expr = (a * u * b) + (u * a.Kleene * b);
        var dfaFromProjRx = expr.Projection(unobs).Simplify.ToDFA;
        var dfaThenProj = expr.ToDFA.Projection(u);

        var obsAlphabet = new AbstractEvent[] { a, b };
        var (_, markFromRx) = CollectLanguages(dfaFromProjRx, obsAlphabet, 6);
        var (_, markFromDfa) = CollectLanguages(dfaThenProj, obsAlphabet, 6);
        Assert.True(markFromRx.SetEquals(markFromDfa));
    }

    [Fact]
    public void ToDFA_StandardRegularExpressions_AcceptExactLanguages()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var ab = new AbstractEvent[] { a, b };

        // 1. Symbol.Epsilon -> accepts only ""
        var epsDfa = Symbol.Epsilon.ToDFA;
        Assert.Equal((true, true), RunWord(epsDfa));
        Assert.Equal((false, false), RunWord(epsDfa, a));

        // 2. Single symbol a -> accepts only "a"
        var aDfa = a.ToDFA;
        Assert.Equal((true, false), RunWord(aDfa));
        Assert.Equal((true, true), RunWord(aDfa, a));
        Assert.Equal((false, false), RunWord(aDfa, a, a));

        // 3. Concatenation a * b -> accepts only "ab"
        var abDfa = (a * b).ToDFA;
        foreach (var w in EnumerateWords(ab, 4))
            Assert.Equal(w.Length == 2 && w[0] == a && w[1] == b, RunWord(abDfa, w).marked);

        // 4. Union a + b -> accepts "a" and "b"
        var unionDfa = (a + b).ToDFA;
        foreach (var w in EnumerateWords(ab, 4))
            Assert.Equal(w.Length == 1 && (w[0] == a || w[0] == b), RunWord(unionDfa, w).marked);

        // 5. KleeneStar a* -> accepts a^n for n >= 0
        var aStarDfa = a.Kleene.ToDFA;
        foreach (var w in EnumerateWords(ab, 5))
            Assert.Equal(w.All(e => e == a), RunWord(aStarDfa, w).marked);

        // 6. Classic (a + b)*.a.b.b -> minimal DFA has 4 states
        var abbRegex = (a + b).Kleene * a * b * b;
        var abbDfa = abbRegex.ToDFA;
        Assert.Equal(4, abbDfa.Minimal.Size);
        foreach (var w in EnumerateWords(ab, 6))
        {
            var expected = w.Length >= 3 && w[^3] == a && w[^2] == b && w[^1] == b;
            Assert.Equal(expected, RunWord(abbDfa, w).marked);
        }

        // 7. Nested a . b* . c
        var abcRegex = a * b.Kleene * c;
        var abcDfa = abcRegex.ToDFA;
        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b, c }, 5))
        {
            var expected = w.Length >= 2 && w[0] == a && w[^1] == c && w.Skip(1).Take(w.Length - 2).All(e => e == b);
            Assert.Equal(expected, RunWord(abcDfa, w).marked);
        }
    }

    [Fact(Skip = "bug: Symbol.Empty.ToDFA exposes Empty.EmptyEvent as an alphabet event rather than the empty language")]
    public void ToDFA_SymbolEmpty_AcceptsEmptyLanguage()
    {
        // Regular expression ∅ denotes the empty language L(∅) = {} (no string is accepted,
        // and ∅ must NOT appear as a real event transition).
        var emptyDfa = Symbol.Empty.ToDFA;

        Assert.DoesNotContain(Empty.EmptyEvent, emptyDfa.Events);
        Assert.False(RunWord(emptyDfa).marked);
        Assert.False(RunWord(emptyDfa, Empty.EmptyEvent).marked);
        Assert.Equal(0, emptyDfa.Trim.Size);
    }

    [Fact]
    public void RoundTrip_SmallDfas_ToRegularExpressionToDfa_PreservesMarkedLanguage()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var ab = new AbstractEvent[] { a, b };

        // 1. Empty DFA -> Symbol.Empty
        var emptyDfa = new DFA(Array.Empty<Transition>(), new State("u", Marking.Unmarked), "Empty").CoaccessiblePart;
        Assert.Equal(Symbol.Empty, emptyDfa.ToRegularExpression);

        // 2. Single marked state (no transitions) -> Symbol.Epsilon
        var singleMarked = new DFA(Array.Empty<Transition>(), new State("m", Marking.Marked), "Eps");
        var rxEps = singleMarked.ToRegularExpression;
        Assert.Equal(Symbol.Epsilon, rxEps);
        Assert.True(RunWord(rxEps.ToDFA).marked);

        // 3. Single transition q0(U) --a--> q1(M)
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Marked);
        var seqA = new DFA(new Transition[] { (q0, a, q1) }, q0, "A");
        AssertMarkedLanguageMatchesRoundTrip(seqA, ab, 5);

        // 4. Loop a*
        var loopA = new DFA(new Transition[] { (q1, a, q1) }, q1, "AStar");
        AssertMarkedLanguageMatchesRoundTrip(loopA, ab, 5);

        // 5. Even number of a's over {a, b}
        var e0 = new State("e0", Marking.Marked);
        var e1 = new State("e1", Marking.Unmarked);
        var evenA = new DFA(
            new Transition[] { (e0, a, e1), (e1, a, e0), (e0, b, e0), (e1, b, e1) },
            e0, "EvenA");
        AssertMarkedLanguageMatchesRoundTrip(evenA, ab, 6);

        // 6. 3-state DFA: q0(U) --a--> q1(U) --b--> q2(M), q1 --a--> q1, q2 --b--> q0
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Marked);
        var threeState = new DFA(
            new Transition[] { (s0, a, s1), (s1, a, s1), (s1, b, s2), (s2, b, s0) },
            s0, "ThreeState");
        AssertMarkedLanguageMatchesRoundTrip(threeState, ab, 6);
    }

    [Fact]
    public void RoundTrip_RandomSmallDfas_ToRegularExpressionToDfa_PreservesMarkedLanguage()
    {
        var rng = new Random(202607);
        var events = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable)
        };

        for (var trial = 0; trial < 15; trial++)
        {
            var g = BuildRandomDfa(rng, events, $"Rx_{trial}", minStates: 2, maxStates: 3, edgeProb: 0.45, markProb: 0.5);
            if (!g.Trim.MarkedStates.Any())
                continue;

            AssertMarkedLanguageMatchesRoundTrip(g, events, 5, $"Trial {trial}");
        }
    }

    private static void AssertMarkedLanguageMatchesRoundTrip(
        DFA original, IReadOnlyList<AbstractEvent> alphabet, int maxLen, string? context = null)
    {
        var rx = original.Clone().ToRegularExpression;
        var rt = rx.ToDFA;

        var (_, markOrig) = CollectLanguages(original, alphabet, maxLen);
        var (_, markRt) = CollectLanguages(rt, alphabet, maxLen);

        Assert.True(markOrig.SetEquals(markRt),
            $"{context ?? original.Name}: L_m mismatch after DFA->Regex->DFA. Regex='{rx}'. " +
            $"Extra: [{string.Join(", ", markRt.Except(markOrig))}], Missing: [{string.Join(", ", markOrig.Except(markRt))}]");
    }
}
