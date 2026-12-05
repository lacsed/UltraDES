using UltraDES;
using UltraDES.Opacity;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Regression tests for the projection / determinization bugs (epsilon handled by merging states instead of
/// epsilon-closure + subset construction): wrong marking of the empty word, extra words, and non-termination on
/// unobservable cycles. References are independent: an epsilon-NFA simulator (textbook closure + subset stepping).
/// </summary>
[Trait("Area", "ProjectionFixes")]
public class ProjectionFixTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event C = new("c", Controllability.Uncontrollable);
    private static readonly Event D = new("d", Controllability.Uncontrollable);

    private static State S(string n, bool marked) => new(n, marked ? Marking.Marked : Marking.Unmarked);

    /// <summary>Runs <paramref name="f"/> on a worker thread; fails instead of hanging if it does not finish.</summary>
    private static T Bounded<T>(Func<T> f, int seconds = 20)
    {
        var task = Task.Run(f);
        Assert.True(task.Wait(TimeSpan.FromSeconds(seconds)), "operation did not terminate (non-terminating epsilon/unobservable cycle?)");
        return task.Result;
    }

    private static NFA Relabel(DFA g, ISet<AbstractEvent> removed) =>
        new(g.Transitions.Select(t => removed.Contains(t.Trigger) ? new Transition(t.Origin, Epsilon.EpsilonEvent, t.Destination) : t),
            g.InitialState, g.Name);

    private static void AssertDfaMatchesNfa(DFA dfa, NFA nfa, IReadOnlyList<AbstractEvent> alphabet, int maxLen, string ctx)
    {
        foreach (var w in EnumerateWords(alphabet, maxLen))
        {
            var expected = RunNfaWord(nfa, w);
            var actual = RunWord(dfa, w);
            Assert.True(expected == actual, $"{ctx}: word [{WordKey(w)}] expected (defined,marked)={expected} got {actual}");
        }
    }

    [Fact]
    public void Projection_UnobservableCycle_Terminates_AndGivesTwoStateCycle()
    {
        // Shape of Random(202603) trial 3: q0 -d-> q2 -c-> q0 (unobservable cycle), q2 -a-> q1, q1 -c-> q1, q1 -a-> q0.
        var q0 = S("q0", false);
        var q1 = S("q1", true);
        var q2 = S("q2", false);
        var g = new DFA(new Transition[]
        {
            (q0, D, q2), (q2, C, q0), (q2, A, q1), (q1, C, q1), (q1, A, q0)
        }, q0, "cyc");

        var p = Bounded(() => g.Projection(C, D));
        Assert.Equal(2, p.Size);
        Assert.Equal(new[] { (AbstractEvent)A }, p.Events.ToArray());
        Assert.Equal((true, false), RunWord(p));          // closure of the initial state {q0,q2} is unmarked
        Assert.Equal((true, true), RunWord(p, A));        // {q1}
        Assert.Equal((true, false), RunWord(p, A, A));    // {q0,q2}
        Assert.Equal((true, true), RunWord(p, A, A, A));
    }

    [Fact]
    public void Projection_SelfLoopsAndLongUnobservableCycles_Terminate()
    {
        var qs = Enumerable.Range(0, 6).Select(i => S($"q{i}", i == 4)).ToArray();
        var ts = new List<Transition>();
        for (var i = 0; i < 6; i++) ts.Add((qs[i], C, qs[(i + 1) % 6]));   // 6-cycle of unobservables
        ts.Add((qs[2], D, qs[2]));                                           // unobservable self-loop
        ts.Add((qs[3], A, qs[0]));
        var g = new DFA(ts, qs[0], "ring");
        var p = Bounded(() => g.Projection(C, D));
        Assert.True(RunWord(p).marked);                  // q4 is in the closure of q0
        Assert.True(RunWord(p, A, A).marked);
        Assert.Equal((false, false), RunWord(p, B));
    }

    [Fact]
    public void Projection_MarkedIffSubsetContainsMarkedState()
    {
        // q0(U) -u-> q1(M): P(Lm) contains the empty word, because the closure {q0,q1} contains q1.
        var q0 = S("q0", false);
        var q1 = S("q1", true);
        var g = new DFA(new Transition[] { (q0, C, q1), (q1, A, q1) }, q0, "m");
        var p = Bounded(() => g.Projection(C));
        Assert.Equal((true, true), RunWord(p));
        Assert.Equal((true, true), RunWord(p, A));

        // q0(M) -u-> q1(U): the closure is still marked because q0 is marked.
        var r0 = S("r0", true);
        var r1 = S("r1", false);
        var h = new DFA(new Transition[] { (r0, C, r1), (r1, A, r1) }, r0, "m2");
        var ph = Bounded(() => h.Projection(C));
        Assert.Equal((true, true), RunWord(ph));
        Assert.Equal((true, false), RunWord(ph, A));
    }

    [Fact]
    public void Projection_MarkedStateReturningToUnmarkedInitial_DoesNotMarkEmptyWord()
    {
        var q0 = S("q0", false);
        var q1 = S("q1", true);
        var g = new DFA(new Transition[] { (q0, A, q1), (q1, C, q0) }, q0, "ret");
        var p = Bounded(() => g.Projection(C));
        Assert.Equal((true, false), RunWord(p));
        Assert.Equal((true, true), RunWord(p, A));
        Assert.Equal((true, true), RunWord(p, A, A));
    }

    [Fact]
    public void Projection_RemovingEverything_GivesSingleStateAutomatonWithoutTransitions()
    {
        var q0 = S("q0", false);
        var q1 = S("q1", true);
        var g = new DFA(new Transition[] { (q0, A, q1), (q1, B, q0) }, q0, "all");
        var p = Bounded(() => g.Projection(A, B));
        Assert.NotNull(p.InitialState);
        Assert.Empty(p.Transitions);
        Assert.True(p.InitialState.IsMarked);           // closure of q0 contains the marked q1
        Assert.Equal(1, p.Size);

        var u = new DFA(new Transition[] { (q0, A, q0) }, q0, "unm");
        var pu = Bounded(() => u.Projection(A));
        Assert.False(pu.InitialState.IsMarked);
        Assert.Empty(pu.Transitions);
    }

    [Fact]
    public void Projection_NothingRemoved_PreservesLanguage()
    {
        var rng = new Random(7101);
        var pool = new AbstractEvent[] { A, B, C };
        for (var i = 0; i < 25; i++)
        {
            var g = BuildRandomDfa(rng, pool, $"id{i}", 2, 5, 0.45);
            var p = Bounded(() => g.Projection(Array.Empty<AbstractEvent>()));
            AssertDfaMatchesNfa(p, Relabel(g, new HashSet<AbstractEvent>()), pool, 5, $"trial {i}");
        }
    }

    [Fact]
    public void Projection_AcceptsLazyEnumerableOfRemovedEvents()
    {
        var q0 = S("q0", true);
        var q1 = S("q1", false);
        var g = new DFA(new Transition[] { (q0, C, q1), (q1, A, q0) }, q0, "lazy");
        var lazy = new[] { "c" }.Select(_ => (AbstractEvent)C);
        var p = Bounded(() => g.Projection(lazy));
        Assert.Equal((true, true), RunWord(p));
        Assert.Equal((true, true), RunWord(p, A));
        Assert.Equal((true, true), RunWord(p, A, A));
    }

    [Fact]
    public void Projection_RandomDfas_MatchEpsilonNfaSimulator()
    {
        var rng = new Random(7102);
        var pool = new AbstractEvent[] { A, B, C, D };
        for (var trial = 0; trial < 120; trial++)
        {
            var g = BuildRandomDfa(rng, pool, $"R{trial}", 2, 6, 0.4);
            var removed = new HashSet<AbstractEvent>();
            foreach (var e in pool) if (rng.NextDouble() < 0.45) removed.Add(e);
            var obs = pool.Where(e => !removed.Contains(e)).ToArray();

            var p = Bounded(() => g.Projection(removed));
            AssertDfaMatchesNfa(p, Relabel(g, removed), obs, 5, $"trial {trial}, removed [{string.Join(",", removed)}]");
        }
    }

    [Fact]
    public void Projection_Composition_StagedEqualsDirect_ManyRandomAutomata()
    {
        var rng = new Random(7103);
        var pool = new AbstractEvent[] { A, B, C, D };
        for (var trial = 0; trial < 60; trial++)
        {
            var g = BuildRandomDfa(rng, pool, $"S{trial}", 2, 6, 0.35);
            var staged = Bounded(() => g.Projection(D).Projection(C));
            var direct = Bounded(() => g.Projection(C, D));
            Assert.True(AreLanguageEquivalent(staged, direct), $"trial {trial}");
        }
    }

    [Fact]
    public void Projection_IsIdempotent()
    {
        var rng = new Random(7104);
        var pool = new AbstractEvent[] { A, B, C };
        for (var trial = 0; trial < 40; trial++)
        {
            var g = BuildRandomDfa(rng, pool, $"I{trial}", 2, 6, 0.4);
            var p1 = Bounded(() => g.Projection(C));
            var p2 = Bounded(() => p1.Projection(C));
            Assert.True(AreLanguageEquivalent(p1, p2), $"trial {trial}");
        }
    }

    [Fact]
    public void Determinize_EpsilonNfaWithCyclesAndSelfLoops_Terminates_AndMatchesSimulator()
    {
        var q = Enumerable.Range(0, 4).Select(i => S($"n{i}", i == 2)).ToArray();
        var nfa = new NFA(new Transition[]
        {
            (q[0], Epsilon.EpsilonEvent, q[0]),   // epsilon self-loop
            (q[0], Epsilon.EpsilonEvent, q[1]),
            (q[1], Epsilon.EpsilonEvent, q[0]),   // epsilon 2-cycle
            (q[1], A, q[2]),
            (q[2], Epsilon.EpsilonEvent, q[3]),
            (q[3], Epsilon.EpsilonEvent, q[2]),   // another epsilon 2-cycle
            (q[3], B, q[0])
        }, q[0], "cyc");
        var dfa = Bounded(() => nfa.Determinize);
        AssertDfaMatchesNfa(dfa, nfa, new AbstractEvent[] { A, B }, 6, "cycles");
        Assert.Equal((true, false), RunWord(dfa));
        Assert.Equal((true, true), RunWord(dfa, A));
    }

    [Fact]
    public void Determinize_RandomEpsilonNfas_MatchSimulator()
    {
        var rng = new Random(7105);
        var obs = new AbstractEvent[] { A, B };
        for (var trial = 0; trial < 150; trial++)
        {
            var n = rng.Next(2, 6);
            var qs = Enumerable.Range(0, n).Select(i => S($"s{trial}_{i}", rng.NextDouble() < 0.35)).ToArray();
            var ts = new List<Transition>();
            for (var s = 0; s < n; s++)
            {
                foreach (var e in new AbstractEvent[] { A, B, Epsilon.EpsilonEvent })
                {
                    var k = rng.Next(0, 3);                                       // 0..2 successors (nondeterminism, eps)
                    for (var j = 0; j < k; j++)
                        if (rng.NextDouble() < 0.5) ts.Add(new Transition(qs[s], e, qs[rng.Next(0, n)]));
                }
            }
            if (ts.Count == 0) ts.Add(new Transition(qs[0], A, qs[0]));
            var distinct = ts.Distinct().ToList();
            var nfa = new NFA(distinct, qs[0], $"N{trial}");
            var dfa = Bounded(() => nfa.Determinize);
            AssertDfaMatchesNfa(dfa, nfa, obs, 5, $"trial {trial}");
        }
    }

    [Fact]
    public void Determinize_ProducesDeterministicAutomatonWithoutEpsilon()
    {
        var rng = new Random(7106);
        var pool = new AbstractEvent[] { A, B, C };
        for (var trial = 0; trial < 40; trial++)
        {
            var g = BuildRandomDfa(rng, pool, $"D{trial}", 2, 6, 0.45);
            var p = Bounded(() => g.Projection(C));
            Assert.DoesNotContain(Epsilon.EpsilonEvent, p.Events);
            Assert.DoesNotContain(C, p.Events);
            var seen = new HashSet<(AbstractState, AbstractEvent)>();
            foreach (var t in p.Transitions) Assert.True(seen.Add((t.Origin, t.Trigger)), $"trial {trial}: nondeterministic");
        }
    }

    [Fact]
    public void RegexToDfa_NestedKleeneStars_TerminateAndAcceptCorrectLanguage()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        // (a* b*)*  = every word over {a,b}
        var expr = (a.Kleene * b.Kleene).Kleene;
        var dfa = Bounded(() => expr.ToDFA);
        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b }, 5))
            Assert.Equal((true, true), RunWord(dfa, w));

        // ((a)*)* = a*
        var dfa2 = Bounded(() => a.Kleene.Kleene.ToDFA);
        Assert.Equal((true, true), RunWord(dfa2));
        Assert.Equal((true, true), RunWord(dfa2, a, a, a));
        Assert.Equal((false, false), RunWord(dfa2, b));

        // (a + b)* b : words ending in b
        var dfa3 = Bounded(() => ((a + b).Kleene * b).ToDFA);
        Assert.Equal((true, false), RunWord(dfa3));
        Assert.Equal((true, true), RunWord(dfa3, a, b));
        Assert.Equal((true, false), RunWord(dfa3, b, a));
    }

    [Fact]
    public void LanguageBasedOpacity_WithUnobservableStars_TerminatesAndIsCorrect()
    {
        var a = new Event("a", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var unobs = new HashSet<AbstractEvent> { c };
        // (a + c)* and a* have the same projection (a*): opaque.
        Assert.True(Bounded(() => OpacityAlgorithms.LanguageBasedOpacity((a + c).Kleene, a.Kleene, unobs)));
        // a* and (a.a)* project to different languages: not equal.
        Assert.False(Bounded(() => OpacityAlgorithms.LanguageBasedOpacity(a.Kleene, (a * a).Kleene, unobs)));
    }
}
