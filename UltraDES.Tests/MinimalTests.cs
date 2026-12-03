using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class MinimalTests
{
    private static Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>> BuildTransitionMap(DFA dfa)
    {
        var map = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>();
        foreach (var s in dfa.States)
            map[s] = new Dictionary<AbstractEvent, AbstractState>();

        foreach (var t in dfa.Transitions)
        {
            if (!map.TryGetValue(t.Origin, out var inner))
            {
                inner = new Dictionary<AbstractEvent, AbstractState>();
                map[t.Origin] = inner;
            }
            inner[t.Trigger] = t.Destination;
        }

        return map;
    }

    private static (bool defined, bool marked) RunWord(DFA dfa, params AbstractEvent[] word)
    {
        var trans = BuildTransitionMap(dfa);
        var current = dfa.InitialState;
        foreach (var e in word)
        {
            if (!trans.TryGetValue(current, out var outgoing) || !outgoing.TryGetValue(e, out var next))
                return (false, false);
            current = next;
        }

        return (true, current.IsMarked);
    }

    /// <summary>
    /// Verifies exact (L, L_m)-language equivalence between two DFAs via bisimulation BFS
    /// from their initial states.
    /// </summary>
    private static bool AreLanguageEquivalent(DFA a, DFA b)
    {
        var events = a.Events.Union(b.Events).Distinct().ToArray();
        var transA = BuildTransitionMap(a);
        var transB = BuildTransitionMap(b);

        var visited = new HashSet<(AbstractState, AbstractState)>();
        var queue = new Queue<(AbstractState, AbstractState)>();
        var start = (a.InitialState, b.InitialState);
        visited.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var (qa, qb) = queue.Dequeue();
            if (qa.IsMarked != qb.IsMarked)
                return false;

            var outA = transA[qa];
            var outB = transB[qb];

            foreach (var e in events)
            {
                var hasA = outA.TryGetValue(e, out var nextA);
                var hasB = outB.TryGetValue(e, out var nextB);
                if (hasA != hasB)
                    return false;

                if (hasA)
                {
                    var pair = (nextA!, nextB!);
                    if (visited.Add(pair))
                        queue.Enqueue(pair);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Reference Moore partition refinement on accessible states to compute the exact
    /// number of equivalence classes of a partial DFA.
    /// </summary>
    private static int ReferenceMinimalStateCount(DFA dfa)
    {
        var acc = dfa.AccessiblePart;
        var states = acc.States.ToArray();
        var n = states.Length;
        if (n <= 1) return n;

        var stateIdx = new Dictionary<AbstractState, int>(n);
        for (var i = 0; i < n; i++)
            stateIdx[states[i]] = i;

        var events = acc.Events.ToArray();
        var m = events.Length;
        var eventIdx = new Dictionary<AbstractEvent, int>(m);
        for (var i = 0; i < m; i++)
            eventIdx[events[i]] = i;

        var delta = new int[n, m];
        for (var i = 0; i < n; i++)
            for (var e = 0; e < m; e++)
                delta[i, e] = -1;

        foreach (var t in acc.Transitions)
            delta[stateIdx[t.Origin], eventIdx[t.Trigger]] = stateIdx[t.Destination];

        var block = new int[n];
        var hasUnmarked = states.Any(s => !s.IsMarked);
        var hasMarked = states.Any(s => s.IsMarked);
        for (var i = 0; i < n; i++)
            block[i] = hasUnmarked && hasMarked ? (states[i].IsMarked ? 1 : 0) : 0;

        while (true)
        {
            var sigMap = new Dictionary<string, int>();
            var nextBlock = new int[n];
            var nextId = 0;
            for (var i = 0; i < n; i++)
            {
                var parts = new int[m + 1];
                parts[0] = block[i];
                for (var e = 0; e < m; e++)
                    parts[e + 1] = delta[i, e] == -1 ? -1 : block[delta[i, e]];

                var key = string.Join(",", parts);
                if (!sigMap.TryGetValue(key, out var id))
                {
                    id = nextId++;
                    sigMap[key] = id;
                }
                nextBlock[i] = id;
            }

            var oldCount = block.Distinct().Count();
            if (nextId == oldCount)
                return nextId;

            block = nextBlock;
        }
    }

    [Fact]
    public void CyclicEquivalentStates_MinimizesToTwoStatesAndPreservesLanguage()
    {
        // Known failing case:
        // s0 --x--> s1, s1 --x--> s0, s0 --y--> s2, s1 --y--> s2
        // s0, s1 unmarked; s2 marked.
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Marked);
        var x = new Event("x", Controllability.Controllable);
        var y = new Event("y", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, x, s1),
                new Transition(s1, x, s0),
                new Transition(s0, y, s2),
                new Transition(s1, y, s2)
            },
            s0,
            "G");

        var min = g.Minimal;

        Assert.Equal(2, min.States.Count());
        Assert.Equal(2, min.Size);
        Assert.False(min.InitialState.IsMarked);
        Assert.Single(min.MarkedStates);
        Assert.True(AreLanguageEquivalent(g, min));

        // Verify concrete words for generated and marked language behavior.
        Assert.Equal((true, false), RunWord(min));
        Assert.Equal((true, false), RunWord(min, x));
        Assert.Equal((true, false), RunWord(min, x, x));
        Assert.Equal((true, true), RunWord(min, y));
        Assert.Equal((true, true), RunWord(min, x, y));
        Assert.Equal((true, true), RunWord(min, x, x, x, y));
        Assert.Equal((false, false), RunWord(min, y, x));
        Assert.Equal((false, false), RunWord(min, y, y));
    }

    [Fact]
    public void AlreadyMinimalAutomaton_DistinguishedByMarkingAndFutureEvent_StaysSameSize()
    {
        // s0 --a--> s1 --b--> s2 (marked)
        // s0, s1 unmarked; s2 marked. All 3 states are pairwise distinguishable.
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, b, s2)
            },
            s0,
            "AlreadyMinimal");

        var min = g.Minimal;

        Assert.Equal(3, min.States.Count());
        Assert.Equal(3, min.Size);
        Assert.True(AreLanguageEquivalent(g, min));
        Assert.True(DFA.Isomorphism(g, min));
    }

    [Fact]
    public void UnreachableState_IsRemovedDuringMinimization()
    {
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Marked);
        var sDead = new State("sDead", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(sDead, b, s1)
            },
            s0,
            "WithUnreachable");

        Assert.Equal(3, g.States.Count());

        var min = g.Minimal;

        Assert.Equal(2, min.States.Count());
        Assert.Equal(2, min.Size);
        Assert.True(AreLanguageEquivalent(g, min));
        Assert.Equal((true, true), RunWord(min, a));
        Assert.Equal((false, false), RunWord(min, b));
    }

    [Fact]
    public void TwoClearlyEquivalentStates_AreMerged()
    {
        // s0 --a--> s1, s0 --b--> s2; s1 --c--> s3(marked), s2 --c--> s3(marked)
        // s1 and s2 have identical marking and identical future -> merged.
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Unmarked);
        var s3 = new State("s3", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s0, b, s2),
                new Transition(s1, c, s3),
                new Transition(s2, c, s3)
            },
            s0,
            "EquivalentPair");

        var min = g.Minimal;

        Assert.Equal(3, min.States.Count());
        Assert.Equal(3, min.Size);
        Assert.True(AreLanguageEquivalent(g, min));
    }

    [Fact]
    public void SingleStateAutomaton_StaysSizeOne()
    {
        var s0 = new State("s0", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);

        var gWithLoop = new DFA(new[] { new Transition(s0, a, s0) }, s0, "SingleLoop");
        var minLoop = gWithLoop.Minimal;
        Assert.Single(minLoop.States);
        Assert.Equal(1, minLoop.Size);
        Assert.True(minLoop.InitialState.IsMarked);
        Assert.True(AreLanguageEquivalent(gWithLoop, minLoop));

        var gNoTransitions = new DFA(Array.Empty<Transition>(), s0, "SingleEmpty");
        var minNoTrans = gNoTransitions.Minimal;
        Assert.Single(minNoTrans.States);
        Assert.Equal(1, minNoTrans.Size);
        Assert.True(minNoTrans.InitialState.IsMarked);
        Assert.True(AreLanguageEquivalent(gNoTransitions, minNoTrans));
    }

    [Fact]
    public void StatesDistinguishedOnlyAfterFollowingCycle_AreNotMerged()
    {
        // Cycle s0 --a--> s1 --a--> s2 --a--> s0 (all unmarked),
        // only s0 has b -> s3 (marked).
        // s0, s1, s2 all have the same marking and all have an 'a' transition back into
        // the cycle, but they are distinguished at depths 1, 2, 3 via 'b'.
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Unmarked);
        var s3 = new State("s3", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, a, s2),
                new Transition(s2, a, s0),
                new Transition(s0, b, s3)
            },
            s0,
            "CycleDistinguished");

        var min = g.Minimal;

        Assert.Equal(4, min.States.Count());
        Assert.Equal(4, min.Size);
        Assert.True(AreLanguageEquivalent(g, min));
        Assert.True(DFA.Isomorphism(g, min));
    }

    [Fact]
    public void ClassicSixStateAutomaton_MinimizesToThreeStates()
    {
        // Classic Hopcroft/Ullman-style 6-state DFA:
        // Accepts strings over {0, 1} whose last two symbols are not both 0? Specifically:
        // q0 --0--> q1, q0 --1--> q2
        // q1 --0--> q0, q1 --1--> q3
        // q2 --0--> q4, q2 --1--> q5
        // q3 --0--> q4, q3 --1--> q5
        // q4 --0--> q4, q4 --1--> q5
        // q5 --0--> q5, q5 --1--> q5
        // Marked: {q2, q3, q4}
        // Equivalence classes: {q0, q1}, {q2, q3, q4}, {q5} -> 3 states.
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Marked);
        var q5 = new State("q5", Marking.Unmarked);
        var e0 = new Event("0", Controllability.Controllable);
        var e1 = new Event("1", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(q0, e0, q1), new Transition(q0, e1, q2),
                new Transition(q1, e0, q0), new Transition(q1, e1, q3),
                new Transition(q2, e0, q4), new Transition(q2, e1, q5),
                new Transition(q3, e0, q4), new Transition(q3, e1, q5),
                new Transition(q4, e0, q4), new Transition(q4, e1, q5),
                new Transition(q5, e0, q5), new Transition(q5, e1, q5)
            },
            q0,
            "ClassicSixState");

        var min = g.Minimal;

        Assert.Equal(3, min.States.Count());
        Assert.Equal(3, min.Size);
        Assert.True(AreLanguageEquivalent(g, min));
        Assert.True(DFA.Isomorphism(min, min.Minimal));
    }

    [Fact]
    public void PartialDfaAllUnmarked_DistinguishesMissingTransition()
    {
        // All states unmarked (single initial block):
        // s0 --a--> s1 --a--> s2 (no outgoing transitions from s2).
        // Must stay 3 states because generated languages differ.
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, a, s2)
            },
            s0,
            "AllUnmarkedChain");

        var min = g.Minimal;

        Assert.Equal(3, min.States.Count());
        Assert.True(AreLanguageEquivalent(g, min));
    }

    [Fact]
    public void PartialDfaWithLargerBlockMissingTransition_SplitsProperly()
    {
        // Unmarked block (size 3): {s0, s1, s2}; Marked block (size 1): {s3}.
        // s0 --a--> s0, s1 --a--> s0, s2 lacks 'a'.
        // s0 --b--> s2, s0 --c--> s3, s1 --c--> s3, s2 --c--> s3.
        // Wait: s0 has b->s2, s1 has b->s2 too so s0 and s1 are equivalent, while s2 lacks 'a' and 'b'.
        // Even though marked block is smaller, unmarked block MUST split on 'a' (into unmarked block).
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var s2 = new State("s2", Marking.Unmarked);
        var s3 = new State("s3", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var g = new DFA(
            new[]
            {
                new Transition(s0, a, s1),
                new Transition(s1, a, s0),
                new Transition(s0, b, s2),
                new Transition(s1, b, s2),
                new Transition(s0, c, s3),
                new Transition(s1, c, s3),
                new Transition(s2, c, s3)
            },
            s0,
            "PartialLargerBlock");

        var min = g.Minimal;

        Assert.Equal(3, min.States.Count());
        Assert.True(AreLanguageEquivalent(g, min));
    }

    [Fact]
    public void RandomPartialDfas_MatchReferenceMooreMinimizationAndPreserveLanguage()
    {
        var rng = new Random(42);

        for (var trial = 0; trial < 60; trial++)
        {
            var numStates = rng.Next(1, 16);
            var numEvents = rng.Next(1, 5);
            var edgeProb = rng.NextDouble() * 0.8 + 0.1;
            var markProb = trial % 5 == 0 ? 0.0 : (trial % 5 == 1 ? 1.0 : rng.NextDouble());

            var states = Enumerable.Range(0, numStates)
                .Select(i => new State($"q{i}", rng.NextDouble() < markProb ? Marking.Marked : Marking.Unmarked))
                .ToArray();

            var events = Enumerable.Range(0, numEvents)
                .Select(i => new Event($"e{i}", i % 2 == 0 ? Controllability.Controllable : Controllability.Uncontrollable))
                .ToArray();

            var transitions = new List<Transition>();
            for (var s = 0; s < numStates; s++)
            {
                for (var e = 0; e < numEvents; e++)
                {
                    if (rng.NextDouble() < edgeProb)
                    {
                        var dest = rng.Next(0, numStates);
                        transitions.Add(new Transition(states[s], events[e], states[dest]));
                    }
                }
            }

            var g = new DFA(transitions, states[0], $"Rand_{trial}");
            var expectedCount = ReferenceMinimalStateCount(g);
            var min = g.Minimal;

            Assert.Equal(expectedCount, min.States.Count());
            Assert.Equal(expectedCount, min.Size);
            Assert.True(AreLanguageEquivalent(g, min), $"Trial {trial}: minimal DFA not language-equivalent to original.");

            // Minimization must be idempotent.
            var min2 = min.Minimal;
            Assert.Equal(expectedCount, min2.States.Count());
            Assert.True(DFA.Isomorphism(min, min2), $"Trial {trial}: minimization is not idempotent.");
        }
    }

    [Fact]
    public void ParallelCompositionOfEquivalentCycles_MinimizesProperly()
    {
        var a0 = new State("a0", Marking.Unmarked);
        var a1 = new State("a1", Marking.Unmarked);
        var a2 = new State("a2", Marking.Marked);
        var b0 = new State("b0", Marking.Marked);
        var b1 = new State("b1", Marking.Marked);
        var x = new Event("x", Controllability.Controllable);
        var y = new Event("y", Controllability.Controllable);

        var g1 = new DFA(
            new[]
            {
                new Transition(a0, x, a1),
                new Transition(a1, x, a0),
                new Transition(a0, y, a2),
                new Transition(a1, y, a2)
            },
            a0,
            "G1");

        var g2 = new DFA(
            new[]
            {
                new Transition(b0, x, b1),
                new Transition(b1, x, b0)
            },
            b0,
            "G2");

        var composed = g1.ParallelCompositionWith(g2);
        var min = composed.Minimal;

        Assert.Equal(2, min.States.Count());
        Assert.Equal(2, min.Size);
        Assert.True(AreLanguageEquivalent(composed, min));
    }
}
