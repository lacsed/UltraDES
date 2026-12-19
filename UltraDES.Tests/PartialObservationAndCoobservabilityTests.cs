using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using Fusion = UltraDES.CoobservabilityArchitecture;

namespace UltraDES.Tests;

/// <summary>Language and counterexample tests for partial-observation supervisory control.</summary>
/// <remarks>Examples exercise the normality of Lin and Wonham, “On Observability of Discrete-Event
/// Systems,” Information Sciences, 1988; the relative observability of Cai, Zhang and Wonham,
/// “Relative Observability of Discrete-Event Systems and Its Supremal Sublanguages,” IEEE TAC, 2015;
/// and the local decisions of Rudie and Wonham, “Think Globally, Act Locally: Decentralized
/// Supervisory Control,” IEEE TAC, 1992.</remarks>
[Trait("Area", "PartialObservation")]
public class PartialObservationAndCoobservabilityTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event H = new("h", Controllability.Controllable);
    private static readonly Event X = new("x", Controllability.Controllable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);
    private static readonly Event V = new("v", Controllability.Uncontrollable);
    private static readonly AbstractEvent[] Visible = { A, B, X };
    private static readonly AbstractEvent[] None = Array.Empty<AbstractEvent>();

    private static DFA Graph(string marked, params (int From, AbstractEvent Event, int To)[] edges)
    {
        State Q(int i) => new(i.ToString(), marked.Contains(i.ToString()) ? Marking.Marked : Marking.Unmarked);
        return new DFA(edges.Select(t => new Transition(Q(t.From), t.Event, Q(t.To))), Q(0), "G");
    }

    private static AbstractEvent[] Project(IEnumerable<AbstractEvent> word, IEnumerable<AbstractEvent> visible) =>
        word.Where(visible.Contains).ToArray();

    private static void AssertSubset(DFA sub, DFA sup)
    {
        if (sub.Size == 0) return;
        Assert.NotNull(sup.InitialState);
        var left = BuildTransitionMap(sub);
        var right = BuildTransitionMap(sup);
        var pending = new Stack<(AbstractState, AbstractState)>();
        var seen = new HashSet<(AbstractState, AbstractState)>();
        pending.Push((sub.InitialState, sup.InitialState));
        while (pending.Count != 0)
        {
            var pair = pending.Pop();
            if (!seen.Add(pair)) continue;
            var (s, t) = pair;
            Assert.False(s.IsMarked && !t.IsMarked);
            foreach (var edge in left[s])
            {
                Assert.True(right[t].TryGetValue(edge.Key, out var target));
                pending.Push((edge.Value, target!));
            }
        }
    }

    /// <summary>The shortest plant witness need not have a short lookalike.</summary>
    [Fact]
    public void NormalityCountsPlantEventsAndClosesHiddenCycles()
    {
        var plant = Graph("012345", (0, H, 1), (1, H, 2), (2, H, 2), (2, A, 3),
            (0, A, 3), (0, B, 4), (4, H, 5));
        var spec = Graph("01234", (0, H, 1), (1, H, 2), (2, H, 2), (2, A, 3), (0, B, 4));
        Assert.False(PartialObservationSynthesis.IsNormal(plant, spec, Visible, out var word));
        Assert.Equal(new AbstractEvent[] { A }, word);
        Assert.True(RunWord(plant, word).defined);
        Assert.False(RunWord(spec, word).defined);
        Assert.True(RunWord(spec, H, H, A).defined);
        Assert.Equal(Project(new[] { H, H, A }, Visible), Project(word, Visible));
        Assert.True(plant.IsNormal(spec, plant.Events, out var success));
        Assert.Empty(success);
        Assert.True(plant.IsNormal(plant, None, out _));
    }

    /// <summary>Hidden controllable events separate normality from relative observability.</summary>
    [Fact]
    public void RelativeButNotNormalCanKeepAHiddenDisablement()
    {
        var plant = Graph("012", (0, A, 1), (1, H, 2));
        var spec = Graph("01", (0, A, 1));
        Assert.True(plant.IsRelativelyObservable(spec, spec, Visible, out var witness));
        Assert.Null(witness);
        Assert.False(plant.IsNormal(spec, Visible, out var word));
        Assert.Equal(new AbstractEvent[] { A, H }, word);
        Assert.True(AreLanguageEquivalent(Graph("0"), plant.SupremalControllableNormal(spec, Visible)));
        Assert.True(AreLanguageEquivalent(spec, plant.SupremalControllableRelativelyObservable(spec, Visible)));
    }

    /// <summary>Checks strict inclusions supCN ⊂ supCRO ⊂ supC and the nonblocking fixed point.</summary>
    [Fact]
    public void SupervisorsFormStrictLanguageChain()
    {
        var plant = Graph("0123456", (0, A, 1), (1, H, 2), (0, B, 3), (3, H, 4), (3, X, 5), (4, X, 6));
        var spec = Graph("01345", (0, A, 1), (0, B, 3), (3, H, 4), (3, X, 5));
        var cn = plant.SupremalControllableNormal(spec, Visible);
        var cro = plant.SupremalControllableRelativelyObservable(spec, Visible);
        var full = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec });
        Assert.True(AreLanguageEquivalent(Graph("034", (0, B, 3), (3, H, 4)), cn));
        Assert.True(AreLanguageEquivalent(Graph("0134", (0, A, 1), (0, B, 3), (3, H, 4)), cro));
        AssertSubset(cn, cro);
        AssertSubset(cro, full);
        Assert.True(RunWord(full, B, X).defined);
        Assert.False(RunWord(cro, B, X).defined);
        Assert.True(RunWord(cro, A).defined);
        Assert.False(RunWord(cn, A).defined);
        Assert.True(plant.IsNormal(cn, Visible, out _));
        Assert.True(plant.IsRelativelyObservable(cro, spec, Visible, out _));
        Assert.True(AreLanguageEquivalent(cn, plant.SupremalControllableNormal(cn, Visible)));
        foreach (var result in new[] { cn, cro })
        {
            Assert.True(result.IsControllable(plant));
            AssertSubset(result, spec);
            Assert.Equal(result.Size, result.Trim.Size);
            Assert.True(plant.Events.ToHashSet().SetEquals(result.Events));
        }
    }

    /// <summary>A forbidden uncontrollable move first removes a state, then its indistinguishable predecessor decisions.</summary>
    [Fact]
    public void UncontrollablePropagationAndObserverSplittingPreserveSafeHistory()
    {
        var plant = Graph("012345", (0, A, 1), (0, B, 1), (0, H, 2), (2, A, 3),
            (1, X, 4), (3, X, 5), (5, U, 5));
        var spec = Graph("012345", (0, A, 1), (0, B, 1), (0, H, 2), (2, A, 3), (1, X, 4), (3, X, 5));
        var expected = Graph("012345", (0, A, 1), (0, B, 5), (0, H, 2), (2, A, 3), (5, X, 4));
        foreach (var result in new[] { plant.SupremalControllableNormal(spec, Visible),
                     plant.SupremalControllableRelativelyObservable(spec, Visible) })
        {
            Assert.True(AreLanguageEquivalent(expected, result));
            Assert.True(result.IsControllable(plant));
            Assert.True(plant.IsNormal(result, Visible, out _));
            Assert.True(plant.IsRelativelyObservable(result, spec, Visible, out _));
        }
    }

    /// <summary>Ambient lookalikes outside the sublanguage remain relevant to event consistency.</summary>
    [Fact]
    public void RelativeWitnessReplaysExtensionOutsideCandidate()
    {
        var plant = Graph("12", (0, H, 1), (0, X, 2), (1, X, 2));
        var sub = Graph("2", (0, X, 2));
        var ambient = Graph("12", (0, H, 1), (0, X, 2));
        Assert.True(plant.IsRelativelyObservable(sub, sub, Visible, out _));
        Assert.False(plant.IsRelativelyObservable(sub, ambient, Visible, out var w));
        Assert.Equal(X, w.Event);
        Assert.Equal(Project(w.Trace, Visible), Project(w.ConfusingTrace, Visible));
        Assert.True(RunWord(sub, w.Trace.Append(w.Event).ToArray()).defined);
        Assert.True(RunWord(ambient, w.ConfusingTrace).defined);
        var opposing = w.ConfusingTrace.Append(w.Event).ToArray();
        Assert.True(RunWord(plant, opposing).defined);
        Assert.False(RunWord(sub, opposing).defined);
    }

    /// <summary>Marking can be withdrawn while preserving a prefix and its observable continuation.</summary>
    [Fact]
    public void MarkingConsistencyIsDistinctFromGeneratedNormality()
    {
        var plant = Graph("012", (0, H, 1), (1, X, 2));
        var spec = Graph("02", (0, H, 1), (1, X, 2));
        Assert.True(plant.IsNormal(spec, Visible, out _));
        Assert.False(plant.IsRelativelyObservable(spec, spec, Visible, out var w));
        Assert.Null(w.Event);
        Assert.True(RunWord(spec, w.Trace).marked);
        Assert.True(RunWord(plant, w.ConfusingTrace).marked);
        Assert.False(RunWord(spec, w.ConfusingTrace).marked);
        var expected = Graph("2", (0, H, 1), (1, X, 2));
        foreach (var result in new[] { plant.SupremalControllableNormal(spec, Visible),
                     plant.SupremalControllableRelativelyObservable(spec, Visible) })
        {
            Assert.True(AreLanguageEquivalent(expected, result));
            Assert.True(plant.IsRelativelyObservable(result, spec, Visible, out _));
        }
    }

    /// <summary>Independent plant and specification components synchronize before the fixed point.</summary>
    [Fact]
    public void ComponentOverloadsAgreeWithExplicitComposition()
    {
        var plants = new[] { Graph("01", (0, A, 1), (1, H, 1)), Graph("0", (0, B, 0)) };
        var specs = new[] { Graph("01", (0, A, 1)), Graph("0", (0, B, 0)) };
        var plant = DFA.ParallelComposition(plants);
        var spec = DFA.ParallelComposition(specs);
        var cn = PartialObservationSynthesis.SupremalControllableNormal(plants, specs, Visible);
        var cro = PartialObservationSynthesis.SupremalControllableRelativelyObservable(plants, specs, Visible);
        Assert.True(AreLanguageEquivalent(plant.SupremalControllableNormal(spec, Visible), cn));
        Assert.True(AreLanguageEquivalent(plant.SupremalControllableRelativelyObservable(spec, Visible), cro));
        Assert.True(RunWord(cn, B, B).defined);
        Assert.False(RunWord(cn, A).defined);
        Assert.True(RunWord(cro, A, B).defined);
    }

    /// <summary>Compares both fixed points with the union of all admissible marked sublanguages of a finite tree.</summary>
    /// <remarks>The oracle uses strings, prefix sets and the defining implications directly, without a verifier.</remarks>
    [Fact]
    public void ExhaustiveFiniteLanguageOracle()
    {
        var plant = Graph("012345678", (0, H, 1), (0, A, 2), (1, A, 3), (0, B, 4),
            (1, B, 5), (4, U, 6), (2, U, 7), (4, H, 8));
        var spec = Graph("012356", (0, H, 1), (0, A, 2), (1, A, 3), (0, B, 4), (1, B, 5), (4, U, 6));
        var feasible = new[] { "", "h", "a", "ha", "b", "hb", "bu", "au", "bh" };
        var allowed = new[] { "", "h", "a", "ha", "hb", "bu" };
        var alphabet = new Dictionary<char, AbstractEvent> { ['h'] = H, ['a'] = A, ['b'] = B, ['u'] = U };
        HashSet<string> Prefixes(HashSet<string> marked) =>
            feasible.Where(s => marked.Any(t => t.StartsWith(s, StringComparison.Ordinal))).ToHashSet();
        var ambient = Prefixes(allowed.ToHashSet());

        foreach (var observed in new[] { "", "ab", "abu", "abh", "abhu" })
        foreach (var normal in new[] { true, false })
        {
            string P(string s) => new(s.Where(ch => observed.Contains(ch)).ToArray());
            var supremum = new HashSet<string>();
            for (var mask = 0; mask < (1 << allowed.Length); mask++)
            {
                var marked = allowed.Where((_, i) => (mask & (1 << i)) != 0).ToHashSet();
                var closed = Prefixes(marked);
                if (closed.Any(s => feasible.Contains(s + "u") && !closed.Contains(s + "u"))) continue;
                if (normal)
                {
                    if (feasible.Any(t => !closed.Contains(t) && closed.Any(s => P(s) == P(t)))) continue;
                    if (feasible.Any(t => !marked.Contains(t) && marked.Any(s => P(s) == P(t)))) continue;
                }
                else
                {
                    if (ambient.Any(t => !marked.Contains(t) && marked.Any(s => P(s) == P(t)))) continue;
                    if (closed.Any(s => ambient.Any(t => P(s) == P(t) && alphabet.Keys.Any(e =>
                            closed.Contains(s + e) && feasible.Contains(t + e) && !closed.Contains(t + e))))) continue;
                }
                supremum.UnionWith(marked);
            }

            var visible = observed.Select(ch => alphabet[ch]).ToArray();
            var result = normal ? plant.SupremalControllableNormal(spec, visible)
                : plant.SupremalControllableRelativelyObservable(spec, visible);
            AssertSubset(result, spec);
            var prefixes = Prefixes(supremum);
            foreach (var s in feasible)
                Assert.Equal((prefixes.Contains(s), supremum.Contains(s)), RunWord(result, s.Select(ch => alphabet[ch]).ToArray()));
        }
    }

    private static DecentralizedControlSite[] SplitSites() => new[]
    {
        new DecentralizedControlSite("left", new[] { U }, new[] { X }),
        new DecentralizedControlSite("right", new[] { V }, new[] { X })
    };

    /// <summary>Two distinct local lookalikes defeat the global decision; giving one site both sensors repairs it.</summary>
    /// <param name="architecture">The veto or authorization rule to exercise.</param>
    [Theory]
    [InlineData(Fusion.ConjunctivePermissive)]
    [InlineData(Fusion.DisjunctiveAntiPermissive)]
    public void SplitSensorsNeedDifferentConfusingTraces(Fusion architecture)
    {
        var plant = Graph("0123", (0, U, 1), (0, V, 2), (0, X, 3), (1, X, 3), (2, X, 3));
        var conjunctive = architecture == Fusion.ConjunctivePermissive;
        var spec = conjunctive
            ? Graph("0123", (0, U, 1), (0, V, 2), (1, X, 3), (2, X, 3))
            : Graph("0123", (0, U, 1), (0, V, 2), (0, X, 3));
        var sites = SplitSites();
        Assert.False(CoobservabilityAlgorithms.IsCoobservable(plant, spec, sites, architecture, out var w));
        Assert.False(plant.IsCoobservable(spec, sites, architecture));
        Assert.False(plant.IsRelativelyCoobservable(spec, spec, sites, architecture, out _));
        Assert.Equal(architecture, w.Architecture);
        Assert.Equal(X, w.Event);
        Assert.Empty(w.Trace);
        Assert.Equal(new AbstractEvent[] { V }, w.ConfusingTraces["left"]);
        Assert.Equal(new AbstractEvent[] { U }, w.ConfusingTraces["right"]);
        var extension = w.Trace.Append(w.Event).ToArray();
        Assert.True(RunWord(plant, extension).defined);
        Assert.Equal(!conjunctive, RunWord(spec, extension).defined);
        foreach (var site in sites)
        {
            var other = w.ConfusingTraces[site.Name];
            Assert.True(RunWord(spec, other).defined);
            Assert.Equal(Project(w.Trace, site.ObservableEvents), Project(other, site.ObservableEvents));
            var opposing = other.Append(w.Event).ToArray();
            Assert.True(RunWord(plant, opposing).defined);
            Assert.Equal(conjunctive, RunWord(spec, opposing).defined);
        }

        sites[0] = new DecentralizedControlSite("left", new[] { U, V }, new[] { X });
        Assert.True(plant.IsCoobservable(spec, sites, architecture, out var success));
        Assert.Null(success);
        Assert.True(CoobservabilityAlgorithms.IsCoobservable(plant, spec, sites, architecture));
        Assert.True(plant.IsRelativelyCoobservable(spec, spec, sites, architecture, out _));
    }

    /// <summary>Sites without control authority cannot resolve a decision even with perfect information.</summary>
    [Fact]
    public void OnlyResponsibleSitesSynchronizeAndSupplyWitnesses()
    {
        var plant = Graph("0123", (0, U, 1), (1, V, 2), (1, X, 3), (2, X, 3));
        var spec = Graph("0123", (0, U, 1), (1, V, 2), (2, X, 3));
        var sites = SplitSites();
        sites[1] = new DecentralizedControlSite("observer", new[] { U, V }, None);
        Assert.False(plant.IsCoobservable(spec, sites, Fusion.ConjunctivePermissive, out var w));
        Assert.Equal(new AbstractEvent[] { U }, w.Trace);
        Assert.Single(w.ConfusingTraces);
        Assert.Equal(new AbstractEvent[] { U, V }, w.ConfusingTraces["left"]);
        Assert.False(plant.IsCoobservable(spec, Array.Empty<DecentralizedControlSite>(),
            Fusion.DisjunctiveAntiPermissive, out var unassigned));
        Assert.Empty(unassigned.ConfusingTraces);
        Assert.Equal(X, unassigned.Event);
    }

    /// <summary>Ambient prefixes can defeat an authorization even when all K prefixes are consistent.</summary>
    [Fact]
    public void AmbientLookalikeCanLeaveKBeforeTheDecision()
    {
        var plant = Graph("012", (0, U, 1), (0, X, 2), (1, X, 2));
        var spec = Graph("02", (0, X, 2));
        var sites = new[] { new DecentralizedControlSite("blind", None, new[] { X }) };
        const Fusion rule = Fusion.DisjunctiveAntiPermissive;
        Assert.True(plant.IsCoobservable(spec, sites, rule));
        Assert.True(plant.IsRelativelyCoobservable(spec, spec, sites, rule, out _));
        Assert.False(plant.IsRelativelyCoobservable(spec, plant, sites, rule, out var w));
        Assert.Equal(new AbstractEvent[] { U }, w.ConfusingTraces["blind"]);
        Assert.True(RunWord(plant, U, w.Event).defined);
        Assert.False(RunWord(spec, U, w.Event).defined);
        var infeasible = Graph("012", (0, U, 1), (0, X, 2));
        Assert.True(infeasible.IsRelativelyCoobservable(spec, infeasible, sites, rule, out _));
    }

    /// <summary>Empty marked behavior, epsilon and unreachable markings have different semantics.</summary>
    [Fact]
    public void EmptySingletonUnmarkedAndDisconnectedAutomata()
    {
        var epsilon = Graph("0");
        var unmarked = Graph("", (0, H, 0));
        var disconnected = Graph("1", (1, X, 1));
        var empty = unmarked.Trim;
        Assert.Equal(0L, empty.Size);
        foreach (var spec in new[] { empty, unmarked, disconnected })
        {
            Assert.Equal(0L, epsilon.SupremalControllableNormal(spec, None).Size);
            Assert.Equal(0L, epsilon.SupremalControllableRelativelyObservable(spec, None).Size);
            Assert.True(epsilon.IsRelativelyObservable(spec, epsilon, None, out _));
        }
        Assert.True(epsilon.IsNormal(empty, None, out _));
        Assert.True(empty.IsNormal(epsilon, None, out _));
        Assert.True(empty.IsCoobservable(epsilon, SplitSites(), Fusion.ConjunctivePermissive));
        Assert.True(epsilon.IsCoobservable(empty, SplitSites(), Fusion.DisjunctiveAntiPermissive));
        Assert.Equal(0L, empty.SupremalControllableNormal(epsilon, None).Size);
        Assert.Equal(0L, PartialObservationSynthesis.SupremalControllableRelativelyObservable(
            new[] { epsilon, empty }, new[] { epsilon }, None).Size);
        Assert.True(AreLanguageEquivalent(epsilon, epsilon.SupremalControllableNormal(epsilon, None)));
        Assert.True(AreLanguageEquivalent(epsilon, epsilon.SupremalControllableRelativelyObservable(epsilon, None)));
        var uncontrollable = Graph("0", (0, U, 0));
        Assert.Equal(0L, uncontrollable.SupremalControllableNormal(epsilon, None).Size);
        Assert.Equal(0L, uncontrollable.SupremalControllableRelativelyObservable(epsilon, None).Size);
    }

    /// <summary>Observation and authority alphabets are immutable snapshots with set semantics.</summary>
    [Fact]
    public void SiteCopiesAlphabets()
    {
        var events = new[] { U, U };
        var site = new DecentralizedControlSite("local", events, new[] { X, X });
        events[0] = V;
        Assert.Equal(U, Assert.Single(site.ObservableEvents));
        Assert.Equal(X, Assert.Single(site.ControllableEvents));
    }

    /// <summary>Null and malformed inputs are rejected before verification or synthesis.</summary>
    [Fact]
    public void InvalidArgumentsAreRejected()
    {
        var g = Graph("0");
        var sites = SplitSites();
        const Fusion rule = Fusion.ConjunctivePermissive;
        Assert.Throws<ArgumentNullException>(() => PartialObservationSynthesis.IsNormal(null!, g, None, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsNormal(null!, None, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsNormal(g, null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsRelativelyObservable(null!, g, None, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsRelativelyObservable(g, null!, None, out _));
        Assert.Throws<ArgumentNullException>(() => g.SupremalControllableNormal(null!, None));
        Assert.Throws<ArgumentNullException>(() => g.SupremalControllableRelativelyObservable(g, null!));
        Assert.Throws<ArgumentNullException>(() => PartialObservationSynthesis.SupremalControllableNormal(null!, new[] { g }, None));
        Assert.Throws<ArgumentException>(() => PartialObservationSynthesis.SupremalControllableRelativelyObservable(
            new[] { g }, Array.Empty<DFA>(), None));
        Assert.Throws<ArgumentException>(() => g.SupremalControllableNormal(g, new AbstractEvent[] { null! }));
        Assert.Throws<ArgumentNullException>(() => new DecentralizedControlSite(null!, None, None));
        Assert.Throws<ArgumentNullException>(() => new DecentralizedControlSite("a", null!, None));
        Assert.Throws<ArgumentNullException>(() => new DecentralizedControlSite("a", None, null!));
        Assert.Throws<ArgumentNullException>(() => CoobservabilityAlgorithms.IsCoobservable(null!, g, sites, rule));
        Assert.Throws<ArgumentNullException>(() => g.IsCoobservable(null!, sites, rule));
        Assert.Throws<ArgumentNullException>(() => g.IsCoobservable(g, null!, rule));
        Assert.Throws<ArgumentNullException>(() => g.IsRelativelyCoobservable(g, null!, sites, rule, out _));
        Assert.Throws<ArgumentException>(() => g.IsCoobservable(g, new[] { sites[0], sites[0] }, rule));
        Assert.Throws<ArgumentException>(() => g.IsCoobservable(g, new DecentralizedControlSite[] { null! }, rule));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.IsCoobservable(g, sites, (Fusion)42));
    }
}
