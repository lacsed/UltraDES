#nullable enable
using UltraDES;
using UltraDES.Efa;
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Round-trip and language-equivalence tests for the model conversion APIs (branch q/conv):
/// PetriNet/ExtendedPetriNet to automata, NFA/DFA to Petri nets and EFAs, regular expressions,
/// and timed event graphs. Seeded random cross-checks use seed 20261215.
/// </summary>
[Trait("Area", "Conversions")]
public class ModelConversionTests
{
    private const int Seed = 20261215;

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Bounded buffer of the given capacity modelled as a Petri net with complementary place pEmpty
    /// (Cassandras &amp; Lafortune 2008, §4.2).
    /// </summary>
    private static (PetriNet Net, PetriMarking M0, PetriTransition Put, PetriTransition Get, Place Full, Place Empty)
        BufferNet(int capacity)
    {
        var full = new Place("pFull");
        var empty = new Place("pEmpty");
        var put = new PetriTransition("tPut");
        var get = new PetriTransition("tGet");
        var net = new PetriNet(
            new[]
            {
                new Arc(empty, put),
                new Arc(put, full),
                new Arc(full, get),
                new Arc(get, empty)
            },
            $"Buffer{capacity}");
        var m0 = new PetriMarking(new (Place, uint)[] { (full, 0u), (empty, (uint)capacity) });
        return (net, m0, put, get, full, empty);
    }

    /// <summary>
    /// Compares the marked languages of two DFAs by bounded trace enumeration (words of length 0..maxLen
    /// over the union alphabet), as a fallback when full bisimulation equivalence is not applicable.
    /// </summary>
    private static bool MarkedLanguagesEqualUpTo(DFA a, DFA b, int maxLen = 6)
    {
        var alphabet = a.Events.Union(b.Events).Distinct().ToArray();
        var (_, markedA) = AutomataTestHelpers.CollectLanguages(a, alphabet, maxLen);
        var (_, markedB) = AutomataTestHelpers.CollectLanguages(b, alphabet, maxLen);
        return markedA.SetEquals(markedB);
    }

    /// <summary>
    /// Builds a random token-conserving (hence bounded) Petri net: every transition has exactly one input
    /// place and one output place with unit weight, so the total token count is invariant.
    /// </summary>
    private static (PetriNet Net, PetriMarking M0) RandomConservativeNet(Random rng)
    {
        var nPlaces = rng.Next(3, 6);
        var nTransitions = rng.Next(3, 7);
        var places = Enumerable.Range(0, nPlaces).Select(i => new Place($"p{i}")).ToArray();
        var arcs = new List<Arc>();
        for (var i = 0; i < nTransitions; i++)
        {
            var t = new PetriTransition($"t{i}");
            var input = places[rng.Next(nPlaces)];
            var output = places[rng.Next(nPlaces)];
            arcs.Add(new Arc(input, t));
            arcs.Add(new Arc(t, output));
        }
        var net = new PetriNet(arcs, "RandomConservative");
        var m0 = new PetriMarking(places.Select(p => (p, (uint)rng.Next(0, 3))));
        return (net, m0);
    }

    /// <summary>Builds a random NFA with possible nondeterministic branches and epsilon transitions.</summary>
    private static NFA RandomNfa(Random rng, string name)
    {
        var nStates = rng.Next(2, 6);
        var states = Enumerable.Range(0, nStates)
            .Select(i => new State($"{name}_q{i}", rng.Next(2) == 0 ? Marking.Marked : Marking.Unmarked))
            .ToArray();
        var a = new Event($"{name}_a", Controllability.Controllable);
        var b = new Event($"{name}_b", Controllability.Uncontrollable);
        var events = new AbstractEvent[] { a, b };

        var transitions = new List<Transition>();
        for (var s = 0; s < nStates; s++)
        {
            for (var e = 0; e < events.Length; e++)
            {
                if (rng.Next(10) < 4)
                    transitions.Add(new Transition(states[s], events[e], states[rng.Next(nStates)]));
                // A second branch on the same event creates genuine nondeterminism.
                if (rng.Next(10) < 2)
                    transitions.Add(new Transition(states[s], events[e], states[rng.Next(nStates)]));
            }
            if (rng.Next(10) < 2)
                transitions.Add(new Transition(states[s], Epsilon.EpsilonEvent, states[rng.Next(nStates)]));
        }

        return new NFA(transitions, states[0], name);
    }

    // ---------------------------------------------------------------------------------------------
    // 1. PetriNet -> automata
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void PetriNet_ToDfa_BoundedBuffer_MatchesReachabilityGraphAndHandBuiltDfa()
    {
        // Cassandras & Lafortune 2008, §4.2: bounded buffer of capacity 3.
        var (net, m0, put, get, _, _) = BufferNet(3);

        var rg = net.ReachabilityGraph(m0);
        var dfa = net.ToDeterministicFiniteAutomaton(m0);

        Assert.Equal(rg.MarkingCount, (int)dfa.Size);
        Assert.Equal(rg.EdgeCount, dfa.Transitions.Count());
        // Default finalMarkings = null: every reachable state is marked (prefix-closed language).
        Assert.Equal(rg.MarkingCount, dfa.MarkedStates.Count());
        // Default events are controllable and named after the transitions.
        Assert.All(dfa.Events, e => Assert.True(e.IsControllable));
        Assert.Equal(new[] { "tGet", "tPut" }, dfa.Events.Select(e => e.ToString()).OrderBy(x => x).ToArray());
        Assert.Equal(net.Name, dfa.Name);
        Assert.Equal("Custom", net.ToDeterministicFiniteAutomaton(m0, name: "Custom").Name);

        var putEvent = new Event("tPut", Controllability.Controllable);
        var getEvent = new Event("tGet", Controllability.Controllable);
        var s0 = new State("0", Marking.Marked);
        var s1 = new State("1", Marking.Marked);
        var s2 = new State("2", Marking.Marked);
        var s3 = new State("3", Marking.Marked);
        var expected = new DFA(
            new[]
            {
                new Transition(s0, putEvent, s1),
                new Transition(s1, putEvent, s2),
                new Transition(s2, putEvent, s3),
                new Transition(s3, getEvent, s2),
                new Transition(s2, getEvent, s1),
                new Transition(s1, getEvent, s0)
            },
            s0,
            "ExpectedBuffer3");

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, dfa));
        Assert.True(DFA.Isomorphism(expected, dfa));

        // The NFA route (no shared labels here) determinizes to the same language.
        var nfa = net.ToNondeterministicFiniteAutomaton(m0);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, nfa.Determinize));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, nfa.ToDeterministicFiniteAutomaton()));

        // Explicit labelling through ToLabeledPetriNet agrees with the direct conversion.
        var labels = new Dictionary<PetriTransition, AbstractEvent> { [put] = putEvent, [get] = getEvent };
        var lpn = net.ToLabeledPetriNet(m0, t => labels[t]);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, lpn.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void PetriNet_ToDfa_FinalMarkings_ProduceLTypeLanguage()
    {
        var (net, m0, put, get, _, _) = BufferNet(3);
        var putEvent = new Event("put", Controllability.Controllable);
        var getEvent = new Event("get", Controllability.Controllable);
        Func<PetriTransition, AbstractEvent> eventOf = t => t == put ? putEvent : getEvent;

        var dfa = net.ToDeterministicFiniteAutomaton(m0, eventOf, finalMarkings: new[] { m0 });
        Assert.Single(dfa.MarkedStates);

        // Hand-built L-type buffer DFA: only the empty-buffer state is marked.
        var s0 = new State("0", Marking.Marked);
        var s1 = new State("1", Marking.Unmarked);
        var s2 = new State("2", Marking.Unmarked);
        var s3 = new State("3", Marking.Unmarked);
        var expected = new DFA(
            new[]
            {
                new Transition(s0, putEvent, s1),
                new Transition(s1, putEvent, s2),
                new Transition(s2, putEvent, s3),
                new Transition(s3, getEvent, s2),
                new Transition(s2, getEvent, s1),
                new Transition(s1, getEvent, s0)
            },
            s0,
            "ExpectedBuffer3_L");
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, dfa));

        // The labelled-net route with the same final markings agrees.
        var lpn = net.ToLabeledPetriNet(m0, eventOf, new[] { m0 });
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, lpn.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void PetriNet_ToDfa_DuplicateLabelsAtSameMarking_ThrowAndNfaRouteWorks()
    {
        // Two transitions enabled at m0 sharing one event label: nondeterministic.
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var q = new Place("q");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var net = new PetriNet(
            new[] { new Arc(p1, t1), new Arc(t1, q), new Arc(p2, t2), new Arc(t2, q) },
            "SharedLabel");
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1u), (p2, 1u) });
        var a = new Event("a", Controllability.Controllable);
        Func<PetriTransition, AbstractEvent> eventOf = _ => a;

        var ex = Assert.Throws<InvalidOperationException>(() => net.ToDeterministicFiniteAutomaton(m0, eventOf));
        Assert.Contains("ToNondeterministicFiniteAutomaton", ex.Message);

        var nfa = net.ToNondeterministicFiniteAutomaton(m0, eventOf);
        var initialState = nfa.InitialState;
        Assert.Equal(2, nfa.Transitions.Count(t => t.Origin == initialState && t.Trigger == a));

        var viaNfa = nfa.Determinize;
        var viaLpn = net.ToLabeledPetriNet(m0, eventOf).ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(viaNfa, viaLpn));
    }

    [Fact]
    public void PetriNet_ToDfa_SilentTransition_ThrowsAndNfaKeepsEpsilon()
    {
        var (net, m0, put, get, _, _) = BufferNet(2);
        Func<PetriTransition, AbstractEvent?> eventOf = t => t == put ? new Event("put", Controllability.Controllable) : null;

        var ex = Assert.Throws<InvalidOperationException>(() => net.ToDeterministicFiniteAutomaton(m0, eventOf));
        Assert.Contains("ToNondeterministicFiniteAutomaton", ex.Message);

        var nfa = net.ToNondeterministicFiniteAutomaton(m0, eventOf);
        Assert.Contains(nfa.Transitions, t => t.Trigger == Epsilon.EpsilonEvent);

        // null label = silent in ToLabeledPetriNet.
        var lpn = net.ToLabeledPetriNet(m0, eventOf);
        Assert.Equal(Epsilon.EpsilonEvent, lpn.Label(get));
        Assert.Contains(Epsilon.EpsilonEvent, lpn.Alphabet);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(nfa.Determinize, lpn.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void PetriNet_UnboundedNet_ThrowsStateSpaceLimitExceeded()
    {
        // Generator transition with no input place: token count grows without bound.
        var p = new Place("p");
        var t = new PetriTransition("tGen");
        var net = new PetriNet(new[] { new Arc(t, p) }, "Unbounded");
        var m0 = new PetriMarking(Array.Empty<(Place, uint)>());

        Assert.Throws<StateSpaceLimitExceededException>(() => net.ToDeterministicFiniteAutomaton(m0, maxMarkings: 50));
        Assert.Throws<StateSpaceLimitExceededException>(() => net.ToNondeterministicFiniteAutomaton(m0, maxMarkings: 50));
    }

    [Fact]
    public void PetriNet_OmegaInitialMarking_ThrowsArgumentException()
    {
        var (net, _, _, _, full, _) = BufferNet(2);
        var omega = new PetriMarking(new (Place, uint?)[] { (full, null) });

        Assert.Throws<ArgumentException>(() => net.ToDeterministicFiniteAutomaton(omega));
        Assert.Throws<ArgumentException>(() => net.ToNondeterministicFiniteAutomaton(omega));
        Assert.Throws<ArgumentException>(() => net.ToLabeledPetriNet(omega));
    }

    [Fact]
    public void PetriNet_MaxMarkingsExceeded_ThrowsStateSpaceLimitExceeded()
    {
        var (net, m0, _, _, _, _) = BufferNet(3); // 4 reachable markings

        Assert.Throws<StateSpaceLimitExceededException>(() => net.ToDeterministicFiniteAutomaton(m0, maxMarkings: 2));
        Assert.Throws<StateSpaceLimitExceededException>(() => net.ToNondeterministicFiniteAutomaton(m0, maxMarkings: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => net.ToDeterministicFiniteAutomaton(m0, maxMarkings: 0));
        Assert.Throws<ArgumentNullException>(() => net.ToDeterministicFiniteAutomaton(null!));
    }

    // ---------------------------------------------------------------------------------------------
    // 2. NFA -> DFA / LabeledPetriNet / RegularExpression
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Nfa_TextbookEndingInAb_ToDfaAliasMatchesDeterminize()
    {
        // Hopcroft-Motwani-Ullman §2.3: NFA accepting strings ending in "ab", with an epsilon branch.
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var q0 = new State("q0");
        var q1 = new State("q1");
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3");
        var nfa = new NFA(
            new[]
            {
                new Transition(q0, a, q0),
                new Transition(q0, b, q0),
                new Transition(q0, a, q1),
                new Transition(q1, b, q2),
                new Transition(q0, Epsilon.EpsilonEvent, q3),
                new Transition(q3, b, q0)
            },
            q0,
            "EndsInAb");

        var viaMethod = nfa.ToDeterministicFiniteAutomaton();
        var viaProperty = nfa.Determinize;
        Assert.Equal(viaProperty.Name, viaMethod.Name);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(viaProperty, viaMethod));

        // Ground truth: accepts exactly the words ending in "ab" (epsilon branch adds b-loops only).
        foreach (var word in AutomataTestHelpers.EnumerateWords(new AbstractEvent[] { a, b }, 5))
        {
            var (defined, marked) = AutomataTestHelpers.RunNfaWord(nfa, word);
            var endsInAb = word.Length >= 2 && word[^2] == a && word[^1] == b;
            Assert.True(defined);
            Assert.Equal(endsInAb, marked);
        }
    }

    [Fact]
    public void Nfa_ToLabeledPetriNet_TextbookRoundTrip()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var q2 = new State("q2", Marking.Marked);
        var nfa = new NFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q0, a, q2),
                new Transition(q1, b, q0),
                new Transition(q2, Epsilon.EpsilonEvent, q0)
            },
            q0,
            "NfaTextbook");

        var lpn = nfa.ToLabeledPetriNet();

        // One place per state, one transition per NFA transition, one token in the initial place.
        Assert.Equal(3, lpn.Net.Places.Count());
        Assert.Equal(4, lpn.Net.Transitions.Count());
        Assert.Equal(1u, lpn.InitialMarking.Values.Sum(v => v.val ?? 0u));
        Assert.NotNull(lpn.FinalMarkings);
        Assert.Equal(2, lpn.FinalMarkings!.Count); // q0 and q2 marked
        Assert.Contains(Epsilon.EpsilonEvent, lpn.Alphabet);

        var roundTrip = lpn.ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(nfa.Determinize, roundTrip));
    }

    [Fact]
    public void Nfa_ToRegularExpression_MarkedLanguageMatchesDeterminize()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var nfa = new NFA(
            new[]
            {
                new Transition(q0, a, q1),
                new Transition(q1, b, q0),
                new Transition(q0, Epsilon.EpsilonEvent, q1)
            },
            q0,
            "NfaRegex");

        var regex = nfa.ToRegularExpression();
        var regexDfa = regex.ToDFA;
        Assert.True(MarkedLanguagesEqualUpTo(nfa.Determinize, regexDfa));
    }

    [Fact]
    public void Nfa_Random_Seeded_LabeledPetriNetRoundTripMatchesDeterminize()
    {
        var rng = new Random(Seed);
        for (var trial = 0; trial < 25; trial++)
        {
            var nfa = RandomNfa(rng, $"R{trial}");
            var expected = nfa.Determinize;

            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, nfa.ToDeterministicFiniteAutomaton()));

            var lpn = nfa.ToLabeledPetriNet();
            var roundTrip = lpn.ToDeterministicFiniteAutomaton();
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, roundTrip),
                $"trial {trial}: NFA -> LabeledPetriNet -> DFA differs from Determinize");

            // Marked language of the regex route agrees up to length 6.
            Assert.True(MarkedLanguagesEqualUpTo(expected, nfa.ToRegularExpression().ToDFA),
                $"trial {trial}: NFA -> RegularExpression -> DFA marked language differs");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // 3. DFA -> NFA / EFA / EfaSystem
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Dfa_ToNfa_RoundTrip_SeededRandom()
    {
        var rng = new Random(Seed);
        var pool = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable),
            new Event("c", Controllability.Controllable)
        };

        for (var trial = 0; trial < 25; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"D{trial}");
            var nfa = dfa.ToNondeterministicFiniteAutomaton();

            Assert.Equal(dfa.Name, nfa.Name);
            Assert.Equal(dfa.InitialState, nfa.InitialState);
            Assert.Equal(dfa.Transitions.Count(), nfa.Transitions.Count());
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, nfa.Determinize),
                $"trial {trial}: DFA -> NFA -> Determinize differs");
        }
    }

    [Fact]
    public void Dfa_ToEfa_Flatten_RoundTrip_SeededRandom()
    {
        var rng = new Random(Seed);
        var pool = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable),
            new Event("c", Controllability.Controllable)
        };

        for (var trial = 0; trial < 25; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"D{trial}");
            var efa = dfa.ToExtendedFiniteAutomaton();

            Assert.Empty(efa.Transitions.SelectMany(t => t.Updates));
            Assert.Equal(dfa.States.Count(), efa.Locations.Count);
            Assert.Equal(dfa.MarkedStates.Count(), efa.MarkedLocations.Count);
            Assert.Equal(dfa.Events.Count(), efa.Alphabet.Count);

            var flattened = efa.Flatten();
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, flattened),
                $"trial {trial}: DFA -> EFA -> Flatten differs");
            Assert.Equal(dfa.AccessiblePart.Size, flattened.Size);
            Assert.True(DFA.Isomorphism(dfa.AccessiblePart, flattened),
                $"trial {trial}: DFA -> EFA -> Flatten not isomorphic to AccessiblePart");

            // Single-plant EfaSystem route agrees as well.
            var system = dfa.ToEfaSystem();
            Assert.Single(system.Plants);
            Assert.Empty(system.Specifications);
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, system.Flatten().Plant));
        }
    }

    [Fact]
    public void Dfa_ToEfa_DuplicateStateNames_AreMadeUnique()
    {
        // Two distinct states sharing the alias "q" (different markings) must become distinct locations.
        var a = new Event("a", Controllability.Controllable);
        var qMarked = new State("q", Marking.Marked);
        var qUnmarked = new State("q", Marking.Unmarked);
        var dfa = new DFA(
            new[] { new Transition(qMarked, a, qUnmarked), new Transition(qUnmarked, a, qMarked) },
            qMarked,
            "DupNames");

        var efa = dfa.ToExtendedFiniteAutomaton();
        Assert.Equal(2, efa.Locations.Count);
        Assert.Equal(2, efa.Locations.Distinct().Count());
        Assert.Single(efa.MarkedLocations);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, efa.Flatten()));
    }

    [Fact]
    public void EfaSystem_FromAutomata_WonhamSmallFactory_SupervisorMatchesMonolithic()
    {
        // Wonham small factory (Ramadge-Wonham 1987; Wonham-Ramadge 1987): two machines and a
        // capacity-1 buffer specification.
        var factory = ClassicPlants.WonhamSmallFactory();
        var plants = new[] { factory.M1, factory.M2 };
        var specs = new[] { factory.Buffer };

        var expected = DFA.MonolithicSupervisor(plants, specs);
        var system = EfaSystem.FromAutomata(plants, specs);
        Assert.Equal(2, system.Plants.Count);
        Assert.Single(system.Specifications);

        var flattenedSup = system.FlattenedMonolithicSupervisor();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, flattenedSup));

        // Symbolic synthesis (BDD fixpoints) expanded back to an explicit automaton agrees too.
        var symbolicSup = system.SymbolicSupervisor().ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, symbolicSup));
    }

    [Fact]
    public void EfaSystem_FromAutomata_SeededRandom_SupervisorMatchesMonolithic()
    {
        var rng = new Random(Seed);
        var pool = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable),
            new Event("c", Controllability.Controllable)
        };

        for (var trial = 0; trial < 15; trial++)
        {
            var plant = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"G{trial}", 2, 4, 0.5, 0.5, ensureInitialMarked: true);
            // Specification events must belong to the plant alphabet (EFA well-formedness rule).
            var spec = AutomataTestHelpers.BuildRandomDfa(
                rng, plant.Events.ToArray(), $"E{trial}", 1, 3, 0.6, 0.6, ensureInitialMarked: true);

            var system = EfaSystem.FromAutomata(new[] { plant }, new[] { spec });
            var actual = system.FlattenedMonolithicSupervisor();
            var expected = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec });

            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, actual),
                $"trial {trial}: EFA flattened supervisor differs from MonolithicSupervisor");
        }
    }

    [Fact]
    public void EfaSystem_FromAutomata_DuplicateAutomatonNames_AreMadeUnique()
    {
        var a = new Event("a", Controllability.Controllable);
        var s0 = new State("s0", Marking.Marked);
        var g1 = new DFA(new[] { new Transition(s0, a, s0) }, s0, "Same");
        var g2 = new DFA(new[] { new Transition(s0, a, s0) }, s0, "Same");

        var system = EfaSystem.FromAutomata(new[] { g1 }, new[] { g2 });
        system.Validate(); // unique names required
        Assert.Equal(2, system.Automata.Select(x => x.Name).Distinct().Count());
    }

    [Fact]
    public void Conversions_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => RegularExpression.FromAutomaton(null!));
        Assert.Throws<ArgumentNullException>(() => EfaSystem.FromAutomata(null!, Array.Empty<DFA>()));
        Assert.Throws<ArgumentNullException>(() => EfaSystem.FromAutomata(Array.Empty<DFA>(), null!));
        Assert.Throws<ArgumentException>(() => EfaSystem.FromAutomata(new DFA[] { null! }, Array.Empty<DFA>()));
    }

    // ---------------------------------------------------------------------------------------------
    // 4. RegularExpression <-> DFA
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Regex_ToDfaAlias_MatchesToDfaProperty()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        // (a + b)* . a : strings whose last letter is a.
        RegularExpression regex = (a + b).Kleene * a;

        var viaMethod = regex.ToDeterministicFiniteAutomaton();
        var viaProperty = regex.ToDFA;
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(viaProperty, viaMethod));

        foreach (var word in AutomataTestHelpers.EnumerateWords(new AbstractEvent[] { a, b }, 5))
        {
            var (_, marked) = AutomataTestHelpers.RunWord(viaMethod, word);
            Assert.Equal(word.Length > 0 && word[^1] == a, marked);
        }
    }

    [Fact]
    public void Regex_FromAutomaton_PrefixClosedDfa_RoundTripIsLanguageEquivalent()
    {
        var rng = new Random(Seed);
        var pool = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Controllable)
        };

        for (var trial = 0; trial < 15; trial++)
        {
            // All states marked: Lm = L is prefix-closed, so the regex round trip preserves both languages.
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"P{trial}", 2, 5, 0.5, markProb: 1.0);
            var regex = RegularExpression.FromAutomaton(dfa);
            Assert.NotNull(regex);
            var roundTrip = regex.ToDeterministicFiniteAutomaton();
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, roundTrip),
                $"trial {trial}: DFA -> RegularExpression -> DFA differs");
        }
    }

    [Fact]
    public void Regex_FromAutomaton_GeneralDfa_PreservesMarkedLanguage()
    {
        var rng = new Random(Seed);
        var pool = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Controllable),
            new Event("c", Controllability.Uncontrollable)
        };

        for (var trial = 0; trial < 15; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"M{trial}", 2, 5, 0.5, 0.4);
            var roundTrip = RegularExpression.FromAutomaton(dfa).ToDFA;
            Assert.True(MarkedLanguagesEqualUpTo(dfa, roundTrip),
                $"trial {trial}: marked language not preserved by regex round trip");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // 5. TimedEventGraph <-> PetriNet
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Teg_ToPetriNet_And_FromPetriNet_RoundTrip()
    {
        // Three-transition cycle with a source transition (Baccelli et al. 1992, ch. 2 dater model).
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var u = new PetriTransition("u");
        var firing = new Dictionary<PetriTransition, double> { [t1] = 0.1, [t2] = 0.2, [t3] = 0.0, [u] = 0.05 };

        var teg = TimedEventGraph.FromArcs(
            new[]
            {
                (t1, t2, 1.5, 1u),
                (t2, t3, 0.5, 0u),
                (t3, t1, 2.0, 2u),
                (u, t1, 0.25, 0u)
            },
            firing,
            "TegCycle");

        var (net, m0) = teg.ToPetriNet();
        Assert.Same(teg.Net, net);
        Assert.Same(teg.InitialMarking, m0);

        // FromPetriNet with the same timing data reproduces arcs, holding times, tokens and firing times.
        var holding = teg.Places.ToDictionary(p => p, teg.HoldingTime);
        var rebuilt = TimedEventGraph.FromPetriNet(net, m0, holding, firing, "TegCycle");
        Assert.Equal(teg.Arcs.Count, rebuilt.Arcs.Count);
        Assert.Equal(
            teg.Arcs.Select(x => (x.From, x.To, x.HoldingTime, x.Tokens)).OrderBy(x => x.From.ToString()).ThenBy(x => x.To.ToString()).ThenBy(x => x.HoldingTime),
            rebuilt.Arcs.Select(x => (x.From, x.To, x.HoldingTime, x.Tokens)).OrderBy(x => x.From.ToString()).ThenBy(x => x.To.ToString()).ThenBy(x => x.HoldingTime));
        Assert.Equal(teg.MaxTokens, rebuilt.MaxTokens);
        Assert.All(rebuilt.Transitions, t => Assert.Equal(teg.FiringTime(t), rebuilt.FiringTime(t)));
        Assert.Equal(new[] { u }, rebuilt.SourceTransitions.ToArray());

        // FromArcs(teg.Arcs...) round-trips the arc list (places are fresh, transitions preserved).
        var fromArcs = TimedEventGraph.FromArcs(
            teg.Arcs.Select(x => (x.From, x.To, x.HoldingTime, x.Tokens)), firing, "TegCycle");
        Assert.Equal(
            teg.Arcs.Select(x => (x.From, x.To, x.HoldingTime, x.Tokens)).OrderBy(x => x.From.ToString()).ThenBy(x => x.To.ToString()).ThenBy(x => x.HoldingTime),
            fromArcs.Arcs.Select(x => (x.From, x.To, x.HoldingTime, x.Tokens)).OrderBy(x => x.From.ToString()).ThenBy(x => x.To.ToString()).ThenBy(x => x.HoldingTime));
        Assert.Equal(teg.MaxTokens, fromArcs.MaxTokens);
    }

    [Fact]
    public void Teg_FromArcs_ParallelArcs_GetDistinctPlaces()
    {
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var teg = TimedEventGraph.FromArcs(new[] { (t1, t2, 1.0, 1u), (t1, t2, 2.0, 3u) });

        Assert.Equal(2, teg.Places.Count);
        Assert.Equal(2, teg.Arcs.Count);
        Assert.Equal(3u, teg.MaxTokens);
        Assert.Equal(4u, teg.InitialMarking.Values.Sum(v => v.val ?? 0u));
    }

    [Fact]
    public void Teg_TryFromPetriNet_MirrorsTryCreate()
    {
        var (net, m0, _, _, _, _) = BufferNet(2); // buffer net is a marked graph (cycle)
        var holding = net.Places.ToDictionary(p => p, _ => 1.0);

        Assert.True(TimedEventGraph.TryFromPetriNet(net, m0, holding, out var teg, out var error));
        Assert.Null(error);
        Assert.NotNull(teg);
        Assert.True(TimedEventGraph.TryCreate(net, m0, holding, out var viaTryCreate, out _));
        Assert.Equal(viaTryCreate!.Arcs.Count, teg!.Arcs.Count);

        Assert.True(TimedEventGraph.TryFromPetriNet(net, m0, holding, null, out var teg2, out var error2, "Named"));
        Assert.Null(error2);
        Assert.Equal("Named", teg2!.Name);

        // Non-marked-graph: a place with two output transitions fails validation.
        var p = new Place("p");
        var ta = new PetriTransition("ta");
        var tb = new PetriTransition("tb");
        var badNet = new PetriNet(new[] { new Arc(p, ta), new Arc(p, tb), new Arc(ta, p) }, "NotMarkedGraph");
        var badM0 = new PetriMarking(new (Place, uint)[] { (p, 1u) });
        var badHolding = new Dictionary<Place, double> { [p] = 1.0 };

        Assert.False(TimedEventGraph.TryFromPetriNet(badNet, badM0, badHolding, out var bad, out var badError));
        Assert.Null(bad);
        Assert.NotNull(badError);
        Assert.Throws<ArgumentException>(() => TimedEventGraph.FromPetriNet(badNet, badM0, badHolding));
    }

    [Fact]
    public void Teg_FromArcs_InvalidInput_Throws()
    {
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        Assert.Throws<ArgumentNullException>(() => TimedEventGraph.FromArcs(null!));
        Assert.Throws<ArgumentException>(() => TimedEventGraph.FromArcs(
            new (PetriTransition, PetriTransition, double, uint)[] { (null!, t2, 1.0, 0u) }));
        Assert.Throws<ArgumentException>(() => TimedEventGraph.FromArcs(new[] { (t1, t2, -1.0, 0u) }));
        Assert.Throws<ArgumentException>(() => TimedEventGraph.FromArcs(new[] { (t1, t2, double.NaN, 0u) }));
        Assert.Throws<ArgumentException>(() => TimedEventGraph.FromArcs(
            new[] { (t1, t2, 1.0, 0u) }, new Dictionary<PetriTransition, double> { [t1] = double.PositiveInfinity }));

        // Empty arc list yields an empty (valid) timed event graph.
        var empty = TimedEventGraph.FromArcs(Array.Empty<(PetriTransition, PetriTransition, double, uint)>());
        Assert.Empty(empty.Arcs);
        Assert.Empty(empty.Transitions);
    }

    // ---------------------------------------------------------------------------------------------
    // 6. ExtendedPetriNet -> automata
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ExtendedPetriNet_ToDfa_InhibitorPriority_MatchesReachable()
    {
        // Priority scheduling with an inhibitor arc (Agerwala 1974; Murata 1989): same net as
        // PetriExtendedArcTests.InhibitorArc_PriorityScheduling_BlocksLowPriorityWhileHighPriorityWaiting.
        var pHigh = new Place("pHigh");
        var pLow = new Place("pLow");
        var pDoneHigh = new Place("pDoneHigh");
        var pDoneLow = new Place("pDoneLow");
        var tHigh = new PetriTransition("tHigh");
        var tLow = new PetriTransition("tLow");
        var baseNet = new PetriNet(
            new[]
            {
                new Arc(pHigh, tHigh),
                new Arc(tHigh, pDoneHigh),
                new Arc(pLow, tLow),
                new Arc(tLow, pDoneLow)
            },
            "Priority");
        var ext = new ExtendedPetriNet(baseNet, inhibitorArcs: new[] { new InhibitorArc(pHigh, tLow) });
        var m0 = new PetriMarking(new (Place, uint)[] { (pHigh, 2u), (pLow, 1u) });

        var reachable = ext.Reachable(m0);
        var dfa = ext.ToDeterministicFiniteAutomaton(m0);
        Assert.Equal(reachable.Count, (int)dfa.Size);
        Assert.Equal(reachable.Count, dfa.MarkedStates.Count()); // default: all marked
        // Forced linear order tHigh, tHigh, tLow: a chain of 4 states.
        Assert.Equal(3, dfa.Transitions.Count());

        var nfa = ext.ToNondeterministicFiniteAutomaton(m0);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, nfa.Determinize));

        // Final markings restrict the marked language to the terminal marking.
        var terminal = ext.Fire(m0, new[] { tHigh, tHigh, tLow });
        var dfaL = ext.ToDeterministicFiniteAutomaton(m0, finalMarkings: new[] { terminal });
        Assert.Single(dfaL.MarkedStates);
    }

    [Fact]
    public void ExtendedPetriNet_ToDfa_ResetArc_MatchesReachable()
    {
        // tAdd fills the buffer (pIdle is a self-loop catalyst); tReset empties it via a reset arc.
        // A finite capacity on pBuf keeps the state space bounded: pBuf in {0, 1, 2}, pIdle = 1.
        var pBuf = new Place("pBuf");
        var pIdle = new Place("pIdle");
        var tAdd = new PetriTransition("tAdd");
        var tReset = new PetriTransition("tReset");
        var baseNet = new PetriNet(
            new[]
            {
                new Arc(pIdle, tAdd),
                new Arc(tAdd, pBuf),
                new Arc(tAdd, pIdle),
                new Arc(pBuf, tReset)
            },
            "ResetBuffer");
        var ext = new ExtendedPetriNet(
            baseNet,
            resetArcs: new[] { new ResetArc(tReset, pBuf) },
            capacities: new Dictionary<Place, uint> { [pBuf] = 2u });
        var m0 = new PetriMarking(new (Place, uint)[] { (pBuf, 0u), (pIdle, 1u) });

        var reachable = ext.Reachable(m0);
        var dfa = ext.ToDeterministicFiniteAutomaton(m0);
        Assert.Equal(3, reachable.Count);
        Assert.Equal(reachable.Count, (int)dfa.Size);
        Assert.Equal(4, dfa.Transitions.Count());
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, ext.ToNondeterministicFiniteAutomaton(m0).Determinize));
    }

    [Fact]
    public void ExtendedPetriNet_SharedLabelsAndErrors()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var q = new Place("q");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");
        var baseNet = new PetriNet(
            new[] { new Arc(p1, t1), new Arc(t1, q), new Arc(p2, t2), new Arc(t2, q) },
            "ExtShared");
        var ext = new ExtendedPetriNet(baseNet);
        var m0 = new PetriMarking(new (Place, uint)[] { (p1, 1u), (p2, 1u) });
        var a = new Event("a", Controllability.Controllable);
        Func<PetriTransition, AbstractEvent> eventOf = _ => a;

        Assert.Throws<InvalidOperationException>(() => ext.ToDeterministicFiniteAutomaton(m0, eventOf));
        var viaNfa = ext.ToNondeterministicFiniteAutomaton(m0, eventOf).Determinize;
        // Subsets: {m0}, {m1, m2} (t1 and t2 leave different residual markings), {q-marking}.
        Assert.Equal(3, (int)viaNfa.Size);

        // Unbounded extended net (generator without inhibitor): bounded exploration throws.
        var p = new Place("p");
        var tGen = new PetriTransition("tGen");
        var unbounded = new ExtendedPetriNet(new PetriNet(new[] { new Arc(tGen, p) }, "ExtUnbounded"));
        var empty = new PetriMarking(Array.Empty<(Place, uint)>());
        Assert.Throws<StateSpaceLimitExceededException>(() => unbounded.ToDeterministicFiniteAutomaton(empty, maxMarkings: 20));
        Assert.Throws<StateSpaceLimitExceededException>(() => unbounded.ToNondeterministicFiniteAutomaton(empty, maxMarkings: 20));

        // Omega markings and invalid limits.
        var omega = new PetriMarking(new (Place, uint?)[] { (p, null) });
        Assert.Throws<ArgumentException>(() => ext.ToDeterministicFiniteAutomaton(omega));
        Assert.Throws<ArgumentOutOfRangeException>(() => ext.ToDeterministicFiniteAutomaton(m0, maxMarkings: 0));
        Assert.Throws<ArgumentNullException>(() => ext.ToDeterministicFiniteAutomaton(null!));
    }

    // ---------------------------------------------------------------------------------------------
    // 7. Seeded random Petri nets
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void PetriNet_SeededRandom_ConservativeNets_ConversionsMatchReachabilityGraph()
    {
        var rng = new Random(Seed);
        for (var trial = 0; trial < 25; trial++)
        {
            var (net, m0) = RandomConservativeNet(rng);
            var rg = net.ReachabilityGraph(m0);

            var dfa = net.ToDeterministicFiniteAutomaton(m0);
            Assert.Equal(rg.MarkingCount, (int)dfa.Size);
            Assert.Equal(rg.EdgeCount, dfa.Transitions.Count());
            Assert.Equal(rg.MarkingCount, dfa.MarkedStates.Count());

            var nfa = net.ToNondeterministicFiniteAutomaton(m0);
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, nfa.Determinize),
                $"trial {trial}: PetriNet -> NFA -> DFA differs from direct DFA");

            Func<PetriTransition, AbstractEvent> defaultLabels = t => new Event(t.ToString(), Controllability.Controllable);
            var lpn = net.ToLabeledPetriNet(m0, defaultLabels);
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, lpn.ToDeterministicFiniteAutomaton()),
                $"trial {trial}: PetriNet -> LabeledPetriNet -> DFA differs");

            // Shared single label: the NFA and labelled-net routes agree; the DFA route throws exactly when
            // some reachable marking enables two transitions.
            var shared = new Event("a", Controllability.Controllable);
            Func<PetriTransition, AbstractEvent> sharedLabels = _ => shared;
            var viaNfa = net.ToNondeterministicFiniteAutomaton(m0, sharedLabels).Determinize;
            var viaLpn = net.ToLabeledPetriNet(m0, sharedLabels).ToDeterministicFiniteAutomaton();
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(viaNfa, viaLpn),
                $"trial {trial}: shared-label NFA and labelled-net routes differ");

            var hasConflict = rg.Markings.Any(m => rg.Enabled(m).Count >= 2);
            if (hasConflict)
                Assert.Throws<InvalidOperationException>(() => net.ToDeterministicFiniteAutomaton(m0, sharedLabels));
            else
                Assert.True(AutomataTestHelpers.AreLanguageEquivalent(viaNfa, net.ToDeterministicFiniteAutomaton(m0, sharedLabels)));
        }
    }

    [Fact]
    public void Dfa_SeededRandom_ToPetriNetRoundTrip()
    {
        // dfa -> LabeledPetriNet (existing ToPetriNet) -> DFA, for completeness of the conversion table.
        var rng = new Random(Seed);
        var pool = new AbstractEvent[]
        {
            new Event("a", Controllability.Controllable),
            new Event("b", Controllability.Uncontrollable)
        };

        for (var trial = 0; trial < 20; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"PN{trial}");
            var lpn = dfa.ToPetriNet();
            var roundTrip = lpn.ToDeterministicFiniteAutomaton();
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, roundTrip),
                $"trial {trial}: DFA -> PetriNet -> DFA differs");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // 8. Assembly hygiene
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void CoreAssembly_HasNoReferenceToUltraDESMaxPlus()
    {
        var core = typeof(DFA).Assembly;
        Assert.DoesNotContain(core.GetReferencedAssemblies(), a => a.Name == "UltraDES.MaxPlus");
        Assert.DoesNotContain(core.GetTypes(), t => t.Namespace != null && t.Namespace.Contains("MaxPlus"));
    }
}
