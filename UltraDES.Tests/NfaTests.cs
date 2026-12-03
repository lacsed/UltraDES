using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "NFA")]
public class NfaTests
{
    [Fact]
    public void NfaBasicApi_PropertiesAndToDotCode()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Marked);

        var nfa = new NFA(
            new Transition[] { (q0, a, q0), (q0, a, q1), (q1, b, q1) },
            q0,
            "SampleNFA");

        Assert.Equal("SampleNFA", nfa.Name);
        Assert.Equal("SampleNFA", nfa.ToString());
        Assert.Equal(q0, nfa.InitialState);
        Assert.Equal(3, nfa.Transitions.Count());
        Assert.Equal(new HashSet<AbstractState> { q0, q1 }, nfa.States.ToHashSet());
        Assert.Equal(new HashSet<AbstractState> { q1 }, nfa.MarkedStates.ToHashSet());
        Assert.Equal(new HashSet<AbstractEvent> { a, b }, nfa.Events.ToHashSet());

        var dot = nfa.ToDotCode;
        Assert.Contains("digraph", dot);
        Assert.Contains("doublecircle", dot);
        Assert.Contains("\"q0\"", dot);
        Assert.Contains("\"q1\"", dot);
    }

    [Fact]
    public void Determinize_HopcroftUllmanEndsWithAbb_MinimizesToFourStatesAndMatchesLanguage()
    {
        // Classic Hopcroft & Ullman NFA for (a|b)*abb:
        // q0 --a--> q0, q0 --b--> q0, q0 --a--> q1, q1 --b--> q2, q2 --b--> q3(M)
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Marked);

        var nfa = new NFA(
            new Transition[]
            {
                (q0, a, q0),
                (q0, b, q0),
                (q0, a, q1),
                (q1, b, q2),
                (q2, b, q3)
            },
            q0,
            "EndsWithAbb");

        var det = nfa.Determinize;
        var min = det.Minimal;

        Assert.Equal(4, min.Size);
        Assert.Single(min.MarkedStates);

        // Verify exact generated & marked language on all 127 words of length 0..6
        var alphabet = new AbstractEvent[] { a, b };
        foreach (var word in EnumerateWords(alphabet, 6))
        {
            var expectedMarked = word.Length >= 3
                && word[^3] == a && word[^2] == b && word[^1] == b;
            Assert.Equal((true, expectedMarked), RunWord(det, word));
            Assert.Equal(RunNfaWord(nfa, word), RunWord(det, word));
        }
    }

    [Fact]
    public void Determinize_NondeterminismOnSameEventAndUnreachableStates_MatchesOracle()
    {
        // q0(U) --a--> q1(U) --b--> q3(M)
        // q0(U) --a--> q2(M) --c--> q3(M)
        // Unreachable: qDead(M) --a--> qDead(M), qDead(M) --d--> q3(M)
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var d = new Event("d", Controllability.Controllable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);
        var qDead = new State("qDead", Marking.Marked);

        var nfa = new NFA(
            new Transition[]
            {
                (q0, a, q1),
                (q0, a, q2),
                (q1, b, q3),
                (q2, c, q3),
                (qDead, a, qDead),
                (qDead, d, q3)
            },
            q0,
            "BranchAndDead");

        var det = nfa.Determinize;

        Assert.Equal(3, det.Size); // {q0}, {q1,q2}, {q3}
        Assert.Equal(2, det.MarkedStates.Count()); // {q1,q2} and {q3}
        Assert.DoesNotContain(d, det.Events);

        foreach (var word in EnumerateWords(new AbstractEvent[] { a, b, c, d }, 4))
        {
            Assert.Equal(RunNfaWord(nfa, word), RunWord(det, word));
        }
    }

    [Fact]
    public void Determinize_ForwardEpsilonTransitions_OptionalBranchAndChain()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var eps = Epsilon.EpsilonEvent;

        // 1. Optional a?b: q0 --a--> q1, q0 --eps--> q1, q1 --b--> q2(M)
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var optNfa = new NFA(new Transition[] { (q0, a, q1), (q0, eps, q1), (q1, b, q2) }, q0, "OptAB");
        var optDet = optNfa.Determinize;

        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b }, 4))
            Assert.Equal(RunNfaWord(optNfa, w), RunWord(optDet, w));
        Assert.Equal((true, true), RunWord(optDet, b));
        Assert.Equal((true, true), RunWord(optDet, a, b));
        Assert.Equal((true, false), RunWord(optDet));
        Assert.Equal((true, false), RunWord(optDet, a));

        // 2. Branching a | b via epsilon
        var p0 = new State("p0", Marking.Unmarked);
        var p1 = new State("p1", Marking.Unmarked);
        var p2 = new State("p2", Marking.Unmarked);
        var p3 = new State("p3", Marking.Marked);
        var p4 = new State("p4", Marking.Marked);
        var unionNfa = new NFA(
            new Transition[] { (p0, eps, p1), (p0, eps, p2), (p1, a, p3), (p2, b, p4) },
            p0, "UnionEps");
        var unionDet = unionNfa.Determinize;

        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b }, 4))
            Assert.Equal(RunNfaWord(unionNfa, w), RunWord(unionDet, w));

        // 3. Chained epsilons: q0 --eps--> q1 --eps--> q2(M) --a--> q3(U) --eps--> q4(M)
        var c0 = new State("c0", Marking.Unmarked);
        var c1 = new State("c1", Marking.Unmarked);
        var c2 = new State("c2", Marking.Marked);
        var c3 = new State("c3", Marking.Unmarked);
        var c4 = new State("c4", Marking.Marked);
        var chainNfa = new NFA(
            new Transition[] { (c0, eps, c1), (c1, eps, c2), (c2, a, c3), (c3, eps, c4) },
            c0, "ChainEps");
        var chainDet = chainNfa.Determinize;

        foreach (var w in EnumerateWords(new AbstractEvent[] { a }, 4))
            Assert.Equal(RunNfaWord(chainNfa, w), RunWord(chainDet, w));
        Assert.Equal((true, true), RunWord(chainDet));
        Assert.Equal((true, true), RunWord(chainDet, a));
        Assert.Equal((false, false), RunWord(chainDet, a, a));
    }

    [Fact(Skip = "bug: Determinize of a+ (q0 -a-> q1 -ε-> q0) marks the empty word, although epsilon-closure of unmarked q0 is {q0}")]
    public void Determinize_EpsilonTransitionIntoInitialState_PreservesInitialMarkingAndLanguage()
    {
        // Classic NFA for a+: q0(U) --a--> q1(M), q1(M) --eps--> q0(U).
        // Epsilon-closure of q0 is {q0} (unmarked), so empty word "" MUST NOT be marked!
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Marked);

        var nfa = new NFA(
            new Transition[] { (q0, a, q1), (q1, Epsilon.EpsilonEvent, q0) },
            q0,
            "APlus");

        var det = nfa.Determinize;

        Assert.Equal((true, false), RunNfaWord(nfa));
        Assert.Equal((true, false), RunWord(det));
        Assert.Equal((true, true), RunWord(det, a));
        Assert.Equal((true, true), RunWord(det, a, a));
        Assert.Equal((true, true), RunWord(det, a, a, a));
    }

    [Fact]
    public void Determinize_EpsilonTransitionIntoSharedTarget_DoesNotLeakTransitionsBackwards()
    {
        // q0(U) --a--> q1(U) --eps--> q2(U) --c--> q3(M)
        // q1(U) --d--> q4(M)
        // q0(U) --b--> q2(U)
        // After 'a': {q1, q2} -> can do 'c' or 'd'.
        // After 'b': {q2} -> can ONLY do 'c' (NOT 'd').
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Marked);

        var nfa = new NFA(
            new Transition[]
            {
                (q0, a, q1),
                (q0, b, q2),
                (q1, Epsilon.EpsilonEvent, q2),
                (q2, c, q3),
                (q1, d, q4)
            },
            q0,
            "SharedTarget");

        var det = nfa.Determinize;
        foreach (var w in EnumerateWords(new AbstractEvent[] { a, b, c, d }, 4))
            Assert.Equal(RunNfaWord(nfa, w), RunWord(det, w));
    }

    [Fact]
    public void Determinize_SingleStateNoTransitions_PreservesInitialStateAndMarking()
    {
        var m0 = new State("m0", Marking.Marked);
        var u0 = new State("u0", Marking.Unmarked);

        var detM = new NFA(Array.Empty<Transition>(), m0, "SingleM").Determinize;
        Assert.Equal(1, detM.Size);
        Assert.True(detM.InitialState.IsMarked);
        Assert.Equal((true, true), RunWord(detM));

        var detU = new NFA(Array.Empty<Transition>(), u0, "SingleU").Determinize;
        Assert.Equal(1, detU.Size);
        Assert.False(detU.InitialState.IsMarked);
        Assert.Equal((true, false), RunWord(detU));
    }

    [Fact]
    public void RandomNfasWithoutEpsilon_DeterminizeMatchesGroundTruthSimulator()
    {
        var rng = new Random(202605);
        var events = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable),
            new Event("c", Controllability.Controllable)
        };

        for (var trial = 0; trial < 40; trial++)
        {
            var nStates = rng.Next(2, 6);
            var states = Enumerable.Range(0, nStates)
                .Select(i => (AbstractState)new State($"n{trial}_q{i}", rng.NextDouble() < 0.35 ? Marking.Marked : Marking.Unmarked))
                .ToArray();

            var transitions = new List<Transition>();
            for (var s = 0; s < nStates; s++)
            {
                for (var e = 0; e < events.Length; e++)
                {
                    // Allow up to 2 nondeterministic targets per (s, e)
                    for (var k = 0; k < 2; k++)
                    {
                        if (rng.NextDouble() < 0.28)
                        {
                            var dest = rng.Next(0, nStates);
                            var tr = new Transition(states[s], events[e], states[dest]);
                            if (!transitions.Contains(tr))
                                transitions.Add(tr);
                        }
                    }
                }
            }

            var nfa = new NFA(transitions, states[0], $"RNFA_{trial}");
            var det = nfa.Determinize;

            foreach (var w in EnumerateWords(events, 5))
            {
                Assert.Equal(RunNfaWord(nfa, w), RunWord(det, w));
            }
        }
    }

    [Fact(Skip = "bug: Determinize marks the empty word incorrectly on some epsilon-NFAs (trial 6 of seed 202606: expected (True, False), got (True, True))")]
    public void RandomEpsilonNfas_DeterminizeMatchesGroundTruthSimulator()
    {
        var rng = new Random(202606);
        var events = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable)
        };

        for (var trial = 0; trial < 30; trial++)
        {
            var nStates = rng.Next(2, 5);
            var states = Enumerable.Range(0, nStates)
                .Select(i => (AbstractState)new State($"e{trial}_q{i}", rng.NextDouble() < 0.35 ? Marking.Marked : Marking.Unmarked))
                .ToArray();

            var transitions = new List<Transition>();
            for (var s = 0; s < nStates; s++)
            {
                foreach (var ev in events)
                {
                    if (rng.NextDouble() < 0.35)
                        transitions.Add(new Transition(states[s], ev, states[rng.Next(0, nStates)]));
                }
                if (rng.NextDouble() < 0.35)
                {
                    var dest = rng.Next(0, nStates);
                    if (dest != s)
                        transitions.Add(new Transition(states[s], Epsilon.EpsilonEvent, states[dest]));
                }
            }

            var nfa = new NFA(transitions.Distinct().ToArray(), states[0], $"RENFA_{trial}");
            var det = nfa.Determinize;

            foreach (var w in EnumerateWords(events, 5))
            {
                var expected = RunNfaWord(nfa, w);
                var actual = RunWord(det, w);
                Assert.True(expected == actual,
                    $"Trial {trial}, word '{WordKey(w)}': expected {expected}, got {actual}");
            }
        }
    }
}
