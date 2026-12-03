using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Projection")]
public class ProjectionTests
{
    private static (HashSet<string> gen, HashSet<string> mark) GroundTruthProjection(
        DFA dfa, IEnumerable<AbstractEvent> removeEvents, int maxLen)
    {
        var removed = removeEvents.ToHashSet();
        var obsAlphabet = dfa.Events.Where(e => !removed.Contains(e)).ToArray();
        var nfaTransitions = dfa.Transitions.Select(t =>
            removed.Contains(t.Trigger)
                ? new Transition(t.Origin, Epsilon.EpsilonEvent, t.Destination)
                : t).ToArray();
        var nfa = new NFA(nfaTransitions, dfa.InitialState, "OracleNFA");

        var gen = new HashSet<string>();
        var mark = new HashSet<string>();
        foreach (var w in EnumerateWords(obsAlphabet, maxLen))
        {
            var (def, mk) = RunNfaWord(nfa, w);
            if (def)
            {
                var key = WordKey(w);
                gen.Add(key);
                if (mk) mark.Add(key);
            }
        }
        return (gen, mark);
    }

    [Fact]
    public void Projection_ClassicNondeterministicObserverExample_MatchesExpectedDfa()
    {
        // Classic C&L projection example creating nondeterminism after erasing u:
        // q0(U) --a--> q1(U) --b--> q3(M)
        // q0(U) --u--> q2(U) --a--> q4(U) --c--> q5(M)
        // Erasing u gives: {q0,q2}(U) --a--> {q1,q4}(U), then b -> {q3}(M) and c -> {q5}(M).
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var u = new Event("u", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Unmarked);
        var q5 = new State("q5", Marking.Marked);

        var g = new DFA(
            new Transition[]
            {
                (q0, a, q1),
                (q1, b, q3),
                (q0, u, q2),
                (q2, a, q4),
                (q4, c, q5)
            },
            q0,
            "G");

        var pParams = g.Projection(u);
        var pEnum = g.Projection((IEnumerable<AbstractEvent>)new AbstractEvent[] { u });

        var e0 = new State("e0", Marking.Unmarked);
        var e1 = new State("e1", Marking.Unmarked);
        var e2 = new State("e2", Marking.Marked);
        var e3 = new State("e3", Marking.Marked);
        var expected = new DFA(
            new Transition[] { (e0, a, e1), (e1, b, e2), (e1, c, e3) },
            e0,
            "Expected");

        Assert.True(AreLanguageEquivalent(expected, pParams));
        Assert.True(AreLanguageEquivalent(expected, pEnum));
        Assert.Equal(new HashSet<AbstractEvent> { a, b, c }, pParams.Events.ToHashSet());
        Assert.Equal(3, pParams.Minimal.Size);

        Assert.Equal((true, false), RunWord(pParams));
        Assert.Equal((true, false), RunWord(pParams, a));
        Assert.Equal((true, true), RunWord(pParams, a, b));
        Assert.Equal((true, true), RunWord(pParams, a, c));
        Assert.Equal((false, false), RunWord(pParams, b));
        Assert.Equal((false, false), RunWord(pParams, u));
    }

    [Fact]
    public void Projection_MultipleRemovedEvents_MatchesExpectedCycle()
    {
        // q0(U) --u1--> q1(U) --a--> q2(U) --u2--> q3(M) --b--> q0(U)
        // L_m(G) = u1 a u2 (b u1 a u2)* -> P({u1,u2})(L_m) = a (b a)*
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var u1 = new Event("u1", Controllability.Uncontrollable);
        var u2 = new Event("u2", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Marked);

        var g = new DFA(
            new Transition[] { (q0, u1, q1), (q1, a, q2), (q2, u2, q3), (q3, b, q0) },
            q0,
            "Cycle");

        var proj = g.Projection(u1, u2);

        var e0 = new State("e0", Marking.Unmarked);
        var e1 = new State("e1", Marking.Marked);
        var expected = new DFA(new Transition[] { (e0, a, e1), (e1, b, e0) }, e0, "Expected");

        Assert.True(AreLanguageEquivalent(expected, proj));
        Assert.Equal(2, proj.Minimal.Size);
    }

    [Fact]
    public void Projection_MarkedStateReachableViaForwardUnobservableEvent_MarksOrigin()
    {
        // Case 1: q0(U) --u--> q1(M) --a--> q2(U)
        // u in L_m(G) => P({u})(u) = epsilon in P(L_m(G)), so initial state must be marked.
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Marked);
        var q2 = new State("q2", Marking.Unmarked);

        var g = new DFA(new Transition[] { (q0, u, q1), (q1, a, q2) }, q0, "ForwardMark");
        var proj = g.Projection(u);

        Assert.Equal((true, true), RunWord(proj));
        Assert.Equal((true, false), RunWord(proj, a));
        Assert.Equal((false, false), RunWord(proj, a, a));

        // Case 2: q0(U) --a--> q1(U) --u--> q2(M)
        // L_m(G) = {au} => P({u})(L_m(G)) = {a} (epsilon unmarked, a marked).
        var p0 = new State("p0", Marking.Unmarked);
        var p1 = new State("p1", Marking.Unmarked);
        var p2 = new State("p2", Marking.Marked);
        var g2 = new DFA(new Transition[] { (p0, a, p1), (p1, u, p2) }, p0, "AfterEventMark");
        var proj2 = g2.Projection(u);

        Assert.Equal((true, false), RunWord(proj2));
        Assert.Equal((true, true), RunWord(proj2, a));
    }

    [Fact(Skip = "bug: Projection/Determinize marks the empty word when a marked state has an unobservable return to the unmarked initial state (epsilon-closure of the initial state is wrongly marked)")]
    public void Projection_UnobservableTransitionFromMarkedStateBackToInitial_DoesNotMarkInitial()
    {
        // q0(U) --a--> q1(M) --u--> q0(U)
        // L_m(G) = a (u a)*  =>  P({u})(L_m(G)) = a+ = {a, aa, aaa, ...}.
        // Empty word epsilon is NOT in P({u})(L_m(G))!
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Marked);

        var g = new DFA(new Transition[] { (q0, a, q1), (q1, u, q0) }, q0, "ReturnToInit");
        var proj = g.Projection(u);

        var e0 = new State("e0", Marking.Unmarked);
        var e1 = new State("e1", Marking.Marked);
        var expected = new DFA(new Transition[] { (e0, a, e1), (e1, a, e1) }, e0, "ExpectedAPlus");

        Assert.Equal((true, false), RunWord(proj));
        Assert.Equal((true, true), RunWord(proj, a));
        Assert.Equal((true, true), RunWord(proj, a, a));
        Assert.True(AreLanguageEquivalent(expected, proj));
    }

    [Fact]
    public void Projection_UnobservableCycle_PreservesExactLanguage()
    {
        // q0(U) --u--> q1(U) --u--> q0(U), q1(U) --a--> q2(M)
        // L_m(G) = u (u u)* a  =>  P({u})(L_m(G)) = {a}, P({u})(L(G)) = {epsilon, a}.
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);

        var g = new DFA(new Transition[] { (q0, u, q1), (q1, u, q0), (q1, a, q2) }, q0, "UnobsCycle");
        var proj = g.Projection(u);

        Assert.Equal((true, false), RunWord(proj));
        Assert.Equal((true, true), RunWord(proj, a));
        Assert.Equal((false, false), RunWord(proj, a, a));
    }

    [Fact]
    public void InverseProjection_AddsSelfLoopsAndPreservesStatesAndMarkings()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Marked);
        var g = new DFA(new Transition[] { (q0, a, q1) }, q0, "G");

        var invParams = g.InverseProjection(b, c);
        var invEnum = g.InverseProjection((IEnumerable<AbstractEvent>)new AbstractEvent[] { b, c });

        Assert.Equal("InvProjection(G)", invParams.Name);
        Assert.Equal(2, invParams.Size);
        Assert.Equal(new HashSet<AbstractEvent> { a, b, c }, invParams.Events.ToHashSet());
        // Original transition (q0, a, q1) + 2 states * 2 self-loops = 5 transitions
        Assert.Equal(5, invParams.Transitions.Count());
        Assert.True(AreLanguageEquivalent(invParams, invEnum));

        // Original DFA must not be mutated
        Assert.Single(g.Events);
        Assert.Single(g.Transitions);

        // Concrete word checks: b and c can appear freely anywhere
        Assert.Equal((true, false), RunWord(invParams));
        Assert.Equal((true, false), RunWord(invParams, b, c, b));
        Assert.Equal((true, true), RunWord(invParams, b, a, c));
        Assert.Equal((true, true), RunWord(invParams, a, b, c, b));
        Assert.Equal((false, false), RunWord(invParams, a, a));

        // Adding already-present event 'a' is a no-op on language
        var invExisting = g.InverseProjection(a);
        Assert.Single(invExisting.Transitions);
        Assert.True(AreLanguageEquivalent(g, invExisting));

        // Empty DFA stays empty
        var emptyDfa = new DFA(Array.Empty<Transition>(), new State("u", Marking.Unmarked), "U").CoaccessiblePart;
        var emptyInv = emptyDfa.InverseProjection(a, b);
        Assert.Equal(0, emptyInv.Size);
    }

    [Fact]
    public void ProjectionAndInverseProjection_RoundTripIdentities()
    {
        // For H over {a, b} and disjoint {c}: P({c})(P^{-1}({c})(H)) == H.
        // For G over {a, b, u}: L(G) subseteq L(P^{-1}({u})(P({u})(G))).
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        var h0 = new State("h0", Marking.Marked);
        var h1 = new State("h1", Marking.Unmarked);
        var h = new DFA(new Transition[] { (h0, a, h1), (h1, b, h0) }, h0, "H");

        var roundTrip = h.InverseProjection(c).Projection(c);
        Assert.True(AreLanguageEquivalent(h, roundTrip));

        // L(G) subseteq L(InvProj(Proj(G)))
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var g = new DFA(new Transition[] { (q0, a, q1), (q1, c, q2), (q2, b, q0) }, q0, "G");
        var lifted = g.Projection(c).InverseProjection(c);

        var alphabet = new AbstractEvent[] { a, b, c };
        var (genG, markG) = CollectLanguages(g, alphabet, 5);
        var (genLifted, markLifted) = CollectLanguages(lifted, alphabet, 5);

        Assert.True(genG.IsSubsetOf(genLifted));
        Assert.True(markG.IsSubsetOf(markLifted));
    }

    [Fact(Skip = "bug: Projection/Determinize accepts extra words vs the textbook projection of the generated language (e.g. trial 11 of seed 202602)")]
    public void RandomDfaProjection_MatchesGroundTruthWordImage()
    {
        var rng = new Random(202602);
        var events = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable),
            new Event("u", Controllability.Uncontrollable)
        };
        var obs = new AbstractEvent[] { events[0], events[1] };

        for (var trial = 0; trial < 40; trial++)
        {
            var g = BuildRandomDfa(rng, events, $"P_{trial}", minStates: 2, maxStates: 6, edgeProb: 0.38);
            var proj = g.Projection(events[2]);

            var (actualGen, actualMark) = CollectLanguages(proj, obs, 5);
            var (expectedGen, expectedMark) = GroundTruthProjection(g, new[] { events[2] }, 5);

            Assert.True(actualGen.SetEquals(expectedGen),
                $"Trial {trial}: L(Proj(G)) != P(L(G)). Extra: [{string.Join(", ", actualGen.Except(expectedGen))}], Missing: [{string.Join(", ", expectedGen.Except(actualGen))}]");
            Assert.True(actualMark.SetEquals(expectedMark),
                $"Trial {trial}: L_m(Proj(G)) != P(L_m(G)). Extra: [{string.Join(", ", actualMark.Except(expectedMark))}], Missing: [{string.Join(", ", expectedMark.Except(actualMark))}]");
        }
    }

    [Fact(Skip = "bug: Projection/Determinize does not terminate on some automata with unobservable cycles (PC_3 / seed 202603 trial 3, Projection(c,d))")]
    public void RandomDfaProjection_CompositionProperty_ProjAOfProjBEqualsProjA()
    {
        // For A subset B subset Sigma:
        // Removing (Sigma \ B) then (B \ A) must yield the same language as removing (Sigma \ A).
        var rng = new Random(202603);
        var events = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Controllable),
            new Event("c", Controllability.Uncontrollable),
            new Event("d", Controllability.Uncontrollable)
        };
        // Keep A = {a, b}, B = {a, b, c}, Sigma = {a, b, c, d}.
        // Remove1 = {d}, Remove2 = {c}, RemoveAll = {c, d}.
        for (var trial = 0; trial < 30; trial++)
        {
            var g = BuildRandomDfa(rng, events, $"PC_{trial}", minStates: 2, maxStates: 6, edgeProb: 0.35);
            var staged = g.Projection(events[3]).Projection(events[2]);
            var direct = g.Projection(events[2], events[3]);

            Assert.True(AreLanguageEquivalent(staged, direct),
                $"Trial {trial}: Proj_A(Proj_B(G)) not language-equivalent to Proj_A(G).");
        }
    }

    [Fact(Skip = "bug: Projection/Determinize does not terminate on some automata with unobservable cycles (PC_3 / seed 202603 trial 3, Projection(c,d))")]
    public void Projection_UnobservableCyclesWhenRemovingMultipleEvents_ShouldTerminateAndMatchLanguage()
    {
        // Isolated from Random(202603) trial 3. Expected: P_{c,d}(G) is a one-event DFA over {a}
        // in which epsilon is marked (q2 is marked and reachable by unobservable events from q0)
        // and a, aa, ... are defined. The call hung for >10s in a standalone repro (killed by timeout).
        var a = new Event("a", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var d = new Event("d", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var g = new DFA(new Transition[]
        {
            (q0, c, q2), (q0, d, q2),
            (q2, c, q0), (q2, a, q1),
            (q1, c, q1), (q1, a, q0)
        }, q0, "PC_3");

        var proj = g.Projection(c, d);
        Assert.True(proj.Size > 0);
        Assert.Equal((true, true), RunWord(proj));
        Assert.Equal((true, false), RunWord(proj, a));
        Assert.Equal((false, false), RunWord(proj, c));
        Assert.Equal((false, false), RunWord(proj, d));
    }
}
