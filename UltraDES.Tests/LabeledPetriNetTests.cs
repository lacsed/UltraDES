#nullable enable
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

[Trait("Area", "PetriNet")]
public class LabeledPetriNetTests
{
    [Fact]
    public void BoundedBufferNet_ToDfa_IsIsomorphicToHandBuiltDfa()
    {
        // Bounded buffer of capacity 3 modelled as a Petri net with complementary place pEmpty
        // (Cassandras & Lafortune 2008, §4.2).
        var pFull = new Place("pFull");
        var pEmpty = new Place("pEmpty");
        var tPut = new PetriTransition("tPut");
        var tGet = new PetriTransition("tGet");

        var net = new PetriNet(
            new[]
            {
                new Arc(pEmpty, tPut),
                new Arc(tPut, pFull),
                new Arc(pFull, tGet),
                new Arc(tGet, pEmpty)
            },
            "Buffer3");

        var put = new Event("put", Controllability.Controllable);
        var get = new Event("get", Controllability.Controllable);
        var labels = new Dictionary<PetriTransition, AbstractEvent>
        {
            [tPut] = put,
            [tGet] = get
        };
        var m0 = new PetriMarking(new (Place, uint)[] { (pFull, 0u), (pEmpty, 3u) });

        // L-type language: only empty buffer is marked.
        var lpnL = new LabeledPetriNet(net, labels, m0, finalMarkings: new[] { m0 });
        Assert.DoesNotContain(Epsilon.EpsilonEvent, lpnL.Alphabet);
        Assert.Equal(2, lpnL.Alphabet.Count);
        Assert.Equal(put, lpnL.Label(tPut));
        Assert.Equal(new[] { tGet }, lpnL.TransitionsLabelled(get).ToArray());

        var dfaFromNetL = lpnL.ToDeterministicFiniteAutomaton();

        var s0 = new State("0", Marking.Marked);
        var s1 = new State("1", Marking.Unmarked);
        var s2 = new State("2", Marking.Unmarked);
        var s3 = new State("3", Marking.Unmarked);
        var expectedL = new DFA(
            new[]
            {
                new Transition(s0, put, s1),
                new Transition(s1, put, s2),
                new Transition(s2, put, s3),
                new Transition(s3, get, s2),
                new Transition(s2, get, s1),
                new Transition(s1, get, s0)
            },
            s0,
            "ExpectedBuffer3_L");

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expectedL, dfaFromNetL));
        Assert.True(DFA.Isomorphism(expectedL, dfaFromNetL));

        // P-type (prefix-closed) language: finalMarkings = null -> every reachable marking is marked.
        var lpnP = new LabeledPetriNet(net, labels, m0, finalMarkings: null);
        Assert.Null(lpnP.FinalMarkings);
        var dfaFromNetP = lpnP.ToDeterministicFiniteAutomaton();

        var p0 = new State("0", Marking.Marked);
        var p1 = new State("1", Marking.Marked);
        var p2 = new State("2", Marking.Marked);
        var p3 = new State("3", Marking.Marked);
        var expectedP = new DFA(
            new[]
            {
                new Transition(p0, put, p1),
                new Transition(p1, put, p2),
                new Transition(p2, put, p3),
                new Transition(p3, get, p2),
                new Transition(p2, get, p1),
                new Transition(p1, get, p0)
            },
            p0,
            "ExpectedBuffer3_P");

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expectedP, dfaFromNetP));
        Assert.True(DFA.Isomorphism(expectedP, dfaFromNetP));
    }

    [Fact]
    public void DfaToPetriNet_RoundTrip_RandomDfasAreLanguageEquivalentAndIsomorphic()
    {
        var rng = new Random(13379);

        for (var trial = 0; trial < 25; trial++)
        {
            var numStates = rng.Next(1, 9);
            var numEvents = rng.Next(1, 5);

            var states = Enumerable.Range(0, numStates)
                .Select(i => new State($"q{i}", rng.Next(2) == 0 ? Marking.Marked : Marking.Unmarked))
                .ToArray();
            var events = Enumerable.Range(0, numEvents)
                .Select(i => new Event($"e{i}", rng.Next(2) == 0 ? Controllability.Controllable : Controllability.Uncontrollable))
                .ToArray();

            var transitions = new List<Transition>();
            foreach (var s in states)
            {
                foreach (var e in events)
                {
                    if (rng.Next(10) < 4)
                    {
                        var dest = states[rng.Next(numStates)];
                        transitions.Add(new Transition(s, e, dest));
                    }
                }
            }

            var dfa = new DFA(transitions, states[0], $"RandDfa_{trial}");
            var lpn = dfa.ToPetriNet();
            var roundTrip = lpn.ToDeterministicFiniteAutomaton();

            // Exact (L, L_m) language equivalence with original DFA.
            Assert.True(
                AutomataTestHelpers.AreLanguageEquivalent(dfa, roundTrip),
                $"Trial {trial}: round-trip DFA is not language-equivalent.");

            // Exact isomorphism against accessible part when events match (accessible part drops unreachable transitions/events).
            var acc = dfa.AccessiblePart;
            if (new HashSet<AbstractEvent>(acc.Events).SetEquals(roundTrip.Events))
            {
                Assert.True(
                    DFA.Isomorphism(acc, roundTrip),
                    $"Trial {trial}: round-trip DFA is not isomorphic to AccessiblePart.");
            }
        }
    }

    [Fact]
    public void DfaToPetriNet_EdgeCases_SingleStateUnmarkedSelfLoopsAndEmpty()
    {
        // Single-state marked DFA with zero transitions.
        var q0m = new State("q0", Marking.Marked);
        var singleMarked = new DFA(Array.Empty<Transition>(), q0m, "SingleMarked");
        var rtMarked = singleMarked.ToPetriNet().ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(singleMarked, rtMarked));
        Assert.True(DFA.Isomorphism(singleMarked, rtMarked));

        // Single-state unmarked DFA with zero transitions (L_m = empty set).
        var q0u = new State("q0", Marking.Unmarked);
        var singleUnmarked = new DFA(Array.Empty<Transition>(), q0u, "SingleUnmarked");
        var lpnUnmarked = singleUnmarked.ToPetriNet();
        Assert.NotNull(lpnUnmarked.FinalMarkings);
        Assert.Empty(lpnUnmarked.FinalMarkings!);
        var rtUnmarked = lpnUnmarked.ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(singleUnmarked, rtUnmarked));
        Assert.True(DFA.Isomorphism(singleUnmarked, rtUnmarked));

        // DFA with self-loop and zero marked states.
        var a = new Event("a", Controllability.Controllable);
        var s0 = new State("s0", Marking.Unmarked);
        var s1 = new State("s1", Marking.Unmarked);
        var selfLoopDfa = new DFA(
            new[] { new Transition(s0, a, s0), new Transition(s1, a, s0) },
            s0,
            "SelfLoopUnmarked");
        var rtSelfLoop = selfLoopDfa.ToPetriNet().ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(selfLoopDfa, rtSelfLoop));

        // Empty DFA (Size == 0) cannot be converted to a Petri net with an initial marking.
        var emptyDfa = singleUnmarked.CoaccessiblePart;
        Assert.Equal(0L, emptyDfa.Size);
        Assert.Throws<InvalidOperationException>(() => emptyDfa.ToPetriNet());
    }

    [Fact]
    public void NondeterministicLabeling_SuccessorsNfaAndDeterminizedDfa_MatchExpectedLanguage()
    {
        // Two enabled transitions at p0 both labelled 'a':
        // t1: p0 -> p1 (then 'b' -> p3 marked)
        // t2: p0 -> p2 (then 'c' -> p4 marked)
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var p4 = new Place("p4");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var t4 = new PetriTransition("t4");

        var net = new PetriNet(
            new[]
            {
                new Arc(p0, t1), new Arc(t1, p1),
                new Arc(p0, t2), new Arc(t2, p2),
                new Arc(p1, t3), new Arc(t3, p3),
                new Arc(p2, t4), new Arc(t4, p4)
            },
            "NondetNet");

        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var m0 = new PetriMarking(new (Place, uint)[] { (p0, 1u) });
        var m1 = new PetriMarking(new (Place, uint)[] { (p1, 1u) });
        var m2 = new PetriMarking(new (Place, uint)[] { (p2, 1u) });
        var m3 = new PetriMarking(new (Place, uint)[] { (p3, 1u) });
        var m4 = new PetriMarking(new (Place, uint)[] { (p4, 1u) });

        var lpn = new LabeledPetriNet(
            net,
            new Dictionary<PetriTransition, AbstractEvent>
            {
                [t1] = a,
                [t2] = a,
                [t3] = b,
                [t4] = c
            },
            m0,
            finalMarkings: new[] { m3, m4 });

        // IDiscreteEventSystem<Marking> reports both nondeterministic successors for 'a'.
        IDiscreteEventSystem<PetriMarking> des = lpn;
        Assert.Equal(new[] { m0 }, des.InitialStates.ToArray());
        Assert.False(des.IsMarked(m0));
        Assert.True(des.IsMarked(m3));
        Assert.Equal(new[] { a }, des.Enabled(m0).ToArray());

        var aSucc = des.Successors(m0, a).ToHashSet();
        Assert.Equal(2, aSucc.Count);
        Assert.Contains(m1, aSucc);
        Assert.Contains(m2, aSucc);
        Assert.Empty(des.Successors(m0, b));

        // NFA preserves nondeterministic branching.
        var nfa = lpn.ToNondeterministicFiniteAutomaton();
        Assert.Equal(4, nfa.Transitions.Count());

        // Determinized DFA accepts { "ab", "ac" }.
        var dfa = lpn.ToDeterministicFiniteAutomaton();
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);
        var expected = new DFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q1, b, q2),
                new Transition(q1, c, q3)
            },
            q0,
            "ExpectedNondet");

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, dfa));
    }

    [Fact]
    public void SilentTransitionsAndEpsilonCycle_DeterminizesWithProperEpsilonClosure()
    {
        // p0 --(silent, unlabelled)--> p1 --(silent, explicit epsilon)--> p0 (epsilon cycle!)
        // p1 --(a)--> p2 (marked)
        // p0 --(b)--> p3 (unmarked)
        // Also p1 is unmarked while p2 is marked; epsilon closure of p0 is {p0, p1} (unmarked),
        // enabling both 'a' (to marked p2) and 'b' (to unmarked p3).
        var p0 = new Place("p0");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var tEps1 = new PetriTransition("tEps1"); // unlabelled -> silent
        var tEps2 = new PetriTransition("tEps2"); // explicitly Epsilon.EpsilonEvent
        var tA = new PetriTransition("tA");
        var tB = new PetriTransition("tB");

        var net = new PetriNet(
            new[]
            {
                new Arc(p0, tEps1), new Arc(tEps1, p1),
                new Arc(p1, tEps2), new Arc(tEps2, p0),
                new Arc(p1, tA), new Arc(tA, p2),
                new Arc(p0, tB), new Arc(tB, p3)
            },
            "SilentCycle");

        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var m0 = new PetriMarking(new (Place, uint)[] { (p0, 1u) });
        var m2 = new PetriMarking(new (Place, uint)[] { (p2, 1u) });

        var lpn = new LabeledPetriNet(
            net,
            new Dictionary<PetriTransition, AbstractEvent>
            {
                // tEps1 intentionally omitted -> defaults to Epsilon.EpsilonEvent
                [tEps2] = Epsilon.EpsilonEvent,
                [tA] = a,
                [tB] = b
            },
            m0,
            finalMarkings: new[] { m2 });

        Assert.Equal(Epsilon.EpsilonEvent, lpn.Label(tEps1));
        Assert.Equal(Epsilon.EpsilonEvent, lpn.Label(tEps2));
        Assert.Contains(Epsilon.EpsilonEvent, lpn.Alphabet);
        Assert.Equal(2, lpn.TransitionsLabelled(Epsilon.EpsilonEvent).Count);

        var dfa = lpn.ToDeterministicFiniteAutomaton();

        var q0 = new State("q0", Marking.Unmarked);
        var qA = new State("qA", Marking.Marked);
        var qB = new State("qB", Marking.Unmarked);
        var expected = new DFA(
            new[]
            {
                new Transition(q0, a, qA),
                new Transition(q0, b, qB)
            },
            q0,
            "ExpectedSilent");

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, dfa));
    }

    [Fact]
    public void ConvertedLabeledPetriNet_WorksWithMonolithicSupervisor()
    {
        // Classic Small Factory (Wonham / Cassandras & Lafortune):
        // Two machines M1, M2 and a 1-slot buffer B modelled as LabeledPetriNets,
        // converted to DFAs and fed into DeterministicFiniteAutomaton.MonolithicSupervisor.
        var a1 = new Event("a1", Controllability.Controllable);
        var b1 = new Event("b1", Controllability.Uncontrollable);
        var a2 = new Event("a2", Controllability.Controllable);
        var b2 = new Event("b2", Controllability.Uncontrollable);

        static LabeledPetriNet BuildMachine(string prefix, AbstractEvent start, AbstractEvent finish)
        {
            var idle = new Place($"{prefix}_idle");
            var work = new Place($"{prefix}_work");
            var tStart = new PetriTransition($"{prefix}_tStart");
            var tFinish = new PetriTransition($"{prefix}_tFinish");
            var net = new PetriNet(
                new[]
                {
                    new Arc(idle, tStart), new Arc(tStart, work),
                    new Arc(work, tFinish), new Arc(tFinish, idle)
                },
                prefix);
            var m0 = new PetriMarking(new (Place, uint)[] { (idle, 1u) });
            return new LabeledPetriNet(
                net,
                new Dictionary<PetriTransition, AbstractEvent> { [tStart] = start, [tFinish] = finish },
                m0,
                finalMarkings: new[] { m0 });
        }

        var m1Net = BuildMachine("M1", a1, b1);
        var m2Net = BuildMachine("M2", a2, b2);

        // Buffer spec: 1-slot buffer between b1 (put) and a2 (take).
        var pEmpty = new Place("B_empty");
        var pFull = new Place("B_full");
        var tPut = new PetriTransition("B_put");
        var tTake = new PetriTransition("B_take");
        var bufNet = new PetriNet(
            new[]
            {
                new Arc(pEmpty, tPut), new Arc(tPut, pFull),
                new Arc(pFull, tTake), new Arc(tTake, pEmpty)
            },
            "Buffer1");
        var bufM0 = new PetriMarking(new (Place, uint)[] { (pEmpty, 1u) });
        var bufLpn = new LabeledPetriNet(
            bufNet,
            new Dictionary<PetriTransition, AbstractEvent> { [tPut] = b1, [tTake] = a2 },
            bufM0,
            finalMarkings: new[] { bufM0 });

        var g1 = m1Net.ToDeterministicFiniteAutomaton();
        var g2 = m2Net.ToDeterministicFiniteAutomaton();
        var spec = bufLpn.ToDeterministicFiniteAutomaton();

        var sup = DFA.MonolithicSupervisor(new[] { g1, g2 }, new[] { spec }, nonBlocking: true);

        // Classical Small Factory monolithic supervisor has 6 reachable states, is controllable and nonblocking.
        Assert.Equal(6L, sup.Size);
        Assert.True(sup.IsControllable(g1, g2));
        Assert.Equal(sup.Size, sup.Trim.Size);

        // Verify supervisor disables a1 when M1 already filled the buffer (after a1, b1 -> a1 must be disabled).
        var (afterA1B1, _) = AutomataTestHelpers.RunWord(sup, a1, b1);
        Assert.True(afterA1B1);
        var (overflowAllowed, _) = AutomataTestHelpers.RunWord(sup, a1, b1, a1);
        Assert.False(overflowAllowed);
        // After a2 takes the part from buffer, a1 is allowed again.
        var (afterA2A1, _) = AutomataTestHelpers.RunWord(sup, a1, b1, a2, a1);
        Assert.True(afterA2A1);
    }

    [Fact]
    public void UnboundedLabeledPetriNet_ThrowsStateSpaceLimitExceededException()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var a = new Event("a", Controllability.Controllable);
        var net = new PetriNet(new[] { new Arc(t, p) }, "Unbounded");
        var m0 = new PetriMarking(new (Place, uint)[] { (p, 0u) });

        var lpn = new LabeledPetriNet(
            net,
            new Dictionary<PetriTransition, AbstractEvent> { [t] = a },
            m0);

        var exNfa = Assert.Throws<StateSpaceLimitExceededException>(() => lpn.ToNondeterministicFiniteAutomaton(maxMarkings: 10));
        Assert.Equal(10L, exNfa.Limit);

        var exDfa = Assert.Throws<StateSpaceLimitExceededException>(() => lpn.ToDeterministicFiniteAutomaton(maxMarkings: 10));
        Assert.Equal(10L, exDfa.Limit);

        Assert.Throws<ArgumentOutOfRangeException>(() => lpn.ToNondeterministicFiniteAutomaton(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => lpn.ToDeterministicFiniteAutomaton(0));

        // Omega initial marking rejected.
        var omega = new PetriMarking(new (Place, uint?)[] { (p, null) });
        Assert.Throws<ArgumentException>(() => new LabeledPetriNet(net, new Dictionary<PetriTransition, AbstractEvent>(), omega));
    }
}
