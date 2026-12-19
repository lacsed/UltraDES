using UltraDES.Bisimulation;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Language, transition-relation and infinite-run checks for the three algorithm families.</summary>
/// <remarks>Examples exercise De Wulf et al. (CAV 2006), van Glabbeek and Weijland (JACM 1996),
/// Milner (IJCAI 1971) and Büchi (1962). The implementation types give the full references.</remarks>
public class NfaBranchingBisimulationBuchiTests
{
    private static readonly AbstractEvent A = new Event("a", Controllability.Controllable);
    private static readonly AbstractEvent B = new Event("b", Controllability.Controllable);
    private static readonly AbstractEvent C = new Event("c", Controllability.Controllable);
    private static readonly AbstractEvent Tau = new Event("tau", Controllability.Uncontrollable);
    private static readonly AbstractEvent Tau2 = new Event("tau2", Controllability.Uncontrollable);
    private static readonly AbstractEvent Eps = Epsilon.EpsilonEvent;
    private static readonly AbstractEvent[] Binary = { A, B };
    private static readonly AbstractEvent[] None = Array.Empty<AbstractEvent>();
    private static readonly State S = new("s");
    private static readonly State X = new("x");
    private static readonly State Y = new("y");
    private static readonly State F = new("f", Marking.Marked);

    private static NFA N(AbstractState start, params Transition[] edges) => new(edges, start, "N");
    private static DFA D(AbstractState start, params Transition[] edges) => new(edges, start, "D");

    private static bool Accepts(DFA dfa, IEnumerable<AbstractEvent> word)
    {
        var state = dfa.InitialState;
        foreach (var letter in word)
        {
            if (!dfa.TryStep(state, letter, out var target)) return false;
            state = target;
        }
        return state.IsMarked;
    }

    /// <summary>Only a marked initial state accepts epsilon in an edgeless NFA.</summary>
    [Fact]
    public void EmptyWordsAndAbsentInitialStates()
    {
        var empty = N(null!);
        var epsilon = N(F);
        Assert.False(empty.IsUniversal(None, out var missing));
        Assert.Empty(missing);
        Assert.True(epsilon.IsUniversal(None));
        Assert.False(epsilon.IsUniversal(new[] { A }, out missing));
        Assert.Equal(new[] { A }, missing);
        Assert.True(empty.AreLanguageEquivalent(N(S), out var same));
        Assert.Empty(same);
        Assert.True(empty.IsSublanguageOf(epsilon));
        Assert.False(epsilon.IsSublanguageOf(empty, out var difference));
        Assert.Empty(difference);
    }

    /// <summary>Closure before, between and after letters terminates even on an epsilon cycle.</summary>
    [Fact]
    public void EpsilonClosureOnBothSides()
    {
        var all = N(S, (S, Eps, X), (X, Eps, S), (X, Eps, F), (X, A, S), (F, B, Y), (Y, Eps, S));
        var star = N(F, (F, A, F), (F, B, F));
        Assert.True(all.IsUniversal(new[] { B, Eps, A, A }, out var word));
        Assert.Empty(word);
        Assert.True(all.AreLanguageEquivalent(star, out _));
        var ab = N(S, (S, Eps, X), (X, A, Y), (Y, Eps, X), (X, B, F));
        Assert.True(ab.IsSublanguageOf(all));
        Assert.False(ab.IsSublanguageOf(N(S, (S, B, F)), out word));
        Assert.Equal(Binary, word);
        Assert.False(all.IsUniversal(new[] { A, B, C }, out word));
        Assert.Equal(new[] { C }, word);
    }

    /// <summary>A deeper, smaller subset must not invalidate a queued shorter counterexample.</summary>
    [Fact]
    public void SupersetPruningPreservesShortestWitness()
    {
        var x = X.ToMarked;
        var y = Y.ToMarked;
        var nfa = N(F, (F, A, x), (F, B, y), (F, B, S), (x, A, y), (x, B, x), (y, B, y));
        Assert.False(nfa.IsUniversal(Binary, out var missing));
        Assert.Equal(new[] { B, A }, missing);
        var dfa = nfa.Determinize;
        Assert.True(Accepts(dfa, None));
        Assert.All(Binary, e => Assert.True(Accepts(dfa, new[] { e })));
        Assert.False(Accepts(dfa, missing));
        Assert.False(nfa.AreLanguageEquivalent(N(F, (F, A, F), (F, B, F)), out var separator));
        Assert.Equal(missing, separator);
    }

    /// <summary>Even an empty right subset must be explored until the left first accepts.</summary>
    [Fact]
    public void InclusionUsesOneLeftRunAndAllRightRuns()
    {
        var left = N(S, (S, A, S), (S, A, X), (X, B, Y), (Y, C, F));
        var right = N(S, (S, A, X), (S, A, Y), (Y, B, F));
        Assert.False(left.IsSublanguageOf(right, out var word));
        Assert.Equal(new[] { A, B, C }, word);
        Assert.True(Accepts(left.Determinize, word));
        Assert.False(Accepts(right.Determinize, word));
        Assert.True(N(S, (S, A, X), (X, B, F)).IsSublanguageOf(right));
    }

    /// <summary>The gadget records the last 40 bits in a powerset, but the initial singleton dominates all sets.</summary>
    [Fact]
    public void ShiftRegisterDoesNotRequireDeterminization()
    {
        var bits = Enumerable.Range(0, 40).Select(i => new State($"bit{i}")).ToArray();
        var edges = new List<Transition> { (F, A, F), (F, B, F), (F, B, bits[0]) };
        for (var i = 1; i < bits.Length; ++i)
            foreach (var e in Binary) edges.Add((bits[i - 1], e, bits[i]));
        var register = new NFA(edges, F, "register");
        Assert.True(register.IsUniversal(Binary));
        Assert.True(N(F, (F, A, F), (F, B, F)).IsSublanguageOf(register));
        Assert.True(register.IsSublanguageOf(N(F, (F, A, F), (F, B, F))));
    }

    /// <summary>Exhausts a family of finite languages and checks both directions against subset construction.</summary>
    [Fact]
    public void AntichainsAgreeWithDeterminizedFiniteLanguages()
    {
        // Every path consumes at most two letters. Thus these seven words are exhaustive
        // for inclusion, and one more length suffices to decide the shortest universality failure.
        var words = new List<AbstractEvent[]> { None };
        for (var length = 1; length <= 3; ++length)
            for (var mask = 0; mask < (1 << length); ++mask)
                words.Add(Enumerable.Range(0, length).Select(i => Binary[(mask >> i) & 1]).ToArray());

        var optional = new Transition[] { (S, Eps, X), (S, A, F), (S, B, X), (X, Eps, F) };
        var family = Enumerable.Range(0, 1 << optional.Length).Select(mask =>
        {
            var edges = optional.Where((_, i) => (mask & (1 << i)) != 0).ToList();
            edges.Add((S, A, X));
            edges.Add((X, B, F));
            var nfa = new NFA(edges, S, "finite");
            return (Nfa: nfa, Dfa: nfa.Determinize);
        }).ToArray();

        foreach (var left in family)
        {
            Assert.False(left.Nfa.IsUniversal(Binary, out var missing));
            Assert.Equal(words.First(w => !Accepts(left.Dfa, w)).Length, missing.Count);
            Assert.False(Accepts(left.Dfa, missing));
            foreach (var right in family)
            {
                var first = words.FirstOrDefault(w => Accepts(left.Dfa, w) && !Accepts(right.Dfa, w));
                var included = left.Nfa.IsSublanguageOf(right.Nfa, out var witness);
                Assert.Equal(first is null, included);
                if (first is null) Assert.Empty(witness);
                else
                {
                    Assert.Equal(first.Length, witness.Count);
                    Assert.True(Accepts(left.Dfa, witness));
                    Assert.False(Accepts(right.Dfa, witness));
                }
            }
        }
    }

    /// <summary>Null automata and alphabets are distinct from empty languages and alphabets.</summary>
    [Fact]
    public void AntichainArgumentChecks()
    {
        var n = N(S);
        Assert.Throws<ArgumentNullException>(() => NfaAntichainAlgorithms.IsUniversal(null!, Binary));
        Assert.Throws<ArgumentNullException>(() => n.IsUniversal(null!, out _));
        Assert.Throws<ArgumentException>(() => n.IsUniversal(new AbstractEvent[] { null! }));
        Assert.Throws<ArgumentNullException>(() => NfaAntichainAlgorithms.IsSublanguageOf(null!, n));
        Assert.Throws<ArgumentNullException>(() => n.IsSublanguageOf(null!, out _));
        Assert.Throws<ArgumentNullException>(() => NfaAntichainAlgorithms.AreLanguageEquivalent(null!, n, out _));
        Assert.Throws<ArgumentNullException>(() => n.AreLanguageEquivalent(null!, out _));
    }

    /// <summary>Weak matching can use a trailing tau to discard the c branch; branching matching cannot.</summary>
    [Fact]
    public void WeakButNotBranchingBisimilar()
    {
        // van Glabbeek–Weijland choice pattern: a.b + tau.a.(tau.b + c) versus a.(tau.b + c).
        var r = new State("r");
        var end = new State("end");
        var left = D(S, (S, A, X), (S, Tau, r), (r, A, Y), (Y, Tau, X), (X, B, end), (Y, C, end));
        var right = D(S, (S, A, Y), (Y, Tau, X), (X, B, end), (Y, C, end));
        var silent = new HashSet<AbstractEvent> { Tau };
        Assert.True(left.IsObservationallyEquivalentTo(right, silent));
        Assert.False(left.IsBranchingBisimilar(right, silent));
        Assert.False(right.IsBranchingBisimilar(left, silent));
    }

    /// <summary>Stuttering around an inert cycle preserves the visible choice even without a bottom vertex.</summary>
    [Fact]
    public void SilentCyclesAndStutteringCollapse()
    {
        var g = D(S, (S, Tau, X), (X, Tau, Y), (Y, Tau, X), (S, Tau2, S), (X, A, F), (Y, B, F));
        var visible = D(S, (S, A, F), (S, B, F));
        var silent = new[] { Tau, Tau2 };
        Assert.True(g.IsBranchingBisimilar(visible, silent));
        Assert.False(g.IsBranchingBisimilar(visible, None));
        var blocks = g.ComputeBranchingBisimulationPartition(silent);
        Assert.Equal(2, blocks.Count);
        Assert.Contains(blocks, block => block.ToHashSet().SetEquals(new[] { S, X, Y }));
        var quotient = g.BranchingBisimulationQuotient(silent);
        Assert.Equal(2, quotient.Transitions.Count());
        Assert.All(quotient.Transitions, t => Assert.Contains(t.Trigger, Binary));
        Assert.True(quotient.Determinize.IsBisimilarTo(visible));
        var loop = D(S, (S, Tau, S));
        Assert.True(loop.IsBranchingBisimilar(D(X), silent));
        Assert.Empty(loop.BranchingBisimulationQuotient(silent).Transitions);
    }

    /// <summary>Non-inert silent actions match across names but must remain present on the quotient.</summary>
    [Fact]
    public void SilentChoicesAreNotAllInert()
    {
        var first = D(S, (S, Tau, X), (X, A, F), (S, B, F));
        var second = D(S, (S, Tau2, X), (X, A, F), (S, B, F));
        var silent = new[] { Tau, Tau2 };
        Assert.True(first.IsBranchingBisimilar(second, silent));
        Assert.False(first.IsBranchingBisimilar(D(S, (S, A, F), (S, B, F)), silent));
        Assert.Contains(first.BranchingBisimulationQuotient(silent).Transitions, t => t.Trigger == Tau);
    }

    /// <summary>A silent SCC may offer two different destinations on the same visible action.</summary>
    [Fact]
    public void QuotientRetainsNondeterministicVisibleChoices()
    {
        var g = D(S, (S, Tau, X), (X, Tau, S), (S, A, Y), (X, A, F));
        var quotient = g.BranchingBisimulationQuotient(new[] { Tau });
        Assert.Equal(2, quotient.Transitions.Select(t => t.Destination).Distinct().Count());
        Assert.All(quotient.Transitions, edge =>
        {
            Assert.Equal(quotient.InitialState, edge.Origin);
            Assert.Equal(A, edge.Trigger);
        });
    }

    /// <summary>Strict marking, disconnected vertices and the strong special case are respected.</summary>
    [Fact]
    public void PartitionIncludesDisconnectedStatesAndOptionalMarking()
    {
        var graph = D(S, (S, A, S), (X, A, X), (F, A, F));
        var partition = graph.ComputeBranchingBisimulationPartition(None);
        Assert.Equal(2, partition.Count);
        foreach (var block in graph.BisimulationPartition())
            Assert.Contains(partition, candidate => block.SetEquals(candidate));
        Assert.Single(graph.ComputeBranchingBisimulationPartition(None, false));
        Assert.True(graph.BranchingBisimulationQuotient(None, false).InitialState.IsMarked);
        Assert.False(D(S).IsBranchingBisimilar(D(F), None));
        Assert.True(D(S).IsBranchingBisimilar(D(F), None, false));
    }

    /// <summary>Simulation is directional; extra moves on the right are harmless but cannot be reversed.</summary>
    [Fact]
    public void SimulationCanBeStrict()
    {
        var small = D(S, (S, A, X), (X, B, F));
        var big = D(S, (S, A, X), (X, B, F), (X, C, X));
        Assert.True(small.IsSimulatedBy(big));
        Assert.False(big.IsSimulatedBy(small));
        Assert.Contains((small.InitialState, big.InitialState), small.ComputeSimulationPreorder(big));
        Assert.DoesNotContain((big.InitialState, small.InitialState), big.ComputeSimulationPreorder(small));
        Assert.False(D(F).IsSimulatedBy(D(S)));
        Assert.True(D(S).IsSimulatedBy(D(F)));
        Assert.True(D(F).IsSimulatedBy(D(S), false));
        Assert.Single(D(F).ComputeSimulationPreorder(D(S), false));
    }

    /// <summary>Bisimilar DFAs simulate one another; disconnected pairs also occur in the full relation.</summary>
    [Fact]
    public void BisimulationImpliesMutualSimulation()
    {
        var one = D(S, (S, A, S));
        var two = D(X, (X, A, Y), (Y, A, X), (F, B, F));
        Assert.True(one.IsBisimilarTo(two));
        Assert.True(one.IsSimulatedBy(two));
        Assert.True(two.IsSimulatedBy(one));
        var reflexive = two.ComputeSimulationPreorder(two);
        Assert.All(two.States, q => Assert.Contains((q, q), reflexive));
        Assert.DoesNotContain(((AbstractState)X, (AbstractState)F), reflexive);
    }

    /// <summary>Zero-state DFAs have no pairs or blocks and cannot furnish a quotient root.</summary>
    [Fact]
    public void ZeroStateDfaAndArgumentChecks()
    {
        var d = D(S, (S, A, S));
        var empty = d.CoaccessiblePart;
        Assert.Empty(empty.ComputeBranchingBisimulationPartition(None));
        Assert.Empty(d.ComputeSimulationPreorder(empty));
        Assert.False(empty.IsSimulatedBy(d));
        Assert.True(BuchiAutomaton.FromDfa(empty).IsEmpty());
        Assert.Throws<ArgumentException>(() => empty.BranchingBisimulationQuotient(None));
        Assert.Throws<ArgumentException>(() => empty.IsBranchingBisimilar(d, None));
        Assert.Throws<ArgumentNullException>(() => d.IsBranchingBisimilar(null!, None));
        Assert.Throws<ArgumentNullException>(() => d.ComputeBranchingBisimulationPartition(null!));
        Assert.Throws<ArgumentNullException>(() => d.BranchingBisimulationQuotient(null!));
        Assert.Throws<ArgumentNullException>(() => d.ComputeSimulationPreorder(null!));
        Assert.Throws<ArgumentNullException>(() => d.IsSimulatedBy(null!));
        Assert.Throws<ArgumentNullException>(() => BranchingBisimulationAlgorithms.IsSimulatedBy(null!, d));
    }

    /// <summary>Neither finite runs, transient acceptance nor unreachable accepting cycles suffice.</summary>
    [Fact]
    public void BuchiEmptinessRequiresReachableRecurrentAcceptance()
    {
        var empty = new BuchiAutomaton(Array.Empty<Transition>(), Array.Empty<AbstractState>(), new[] { F });
        Assert.Empty(empty.InitialStates);
        Assert.Single(empty.States);
        Assert.True(empty.IsEmpty());
        Assert.True(BuchiAutomaton.FromDfa(D(S, (S, A, F))).IsEmpty());
        Assert.True(BuchiAutomaton.FromNfa(N(S, (S, A, S), (F, B, F))).IsEmpty());
        var transient = BuchiAutomaton.FromDfa(D(F, (F, A, S), (S, A, S)));
        Assert.True(transient.IsEmpty(out var prefix, out var cycle));
        Assert.Empty(prefix);
        Assert.Empty(cycle);
        Assert.False(transient.AcceptsLasso(None, new[] { A }));
        var isolated = BuchiAutomaton.FromNfa(N(F));
        Assert.Equal(F, Assert.Single(isolated.AcceptingStates));
        Assert.True(isolated.IsEmpty());
    }

    /// <summary>A nondeterministic run from the second root reaches an accepting non-root SCC member.</summary>
    [Fact]
    public void ExtractedLassoVisitsTheExplicitAcceptingSet()
    {
        var edges = new Transition[] { (F, A, F), (S, A, F), (S, A, X), (X, B, Y), (Y, C, X) };
        var automaton = new BuchiAutomaton(edges, new[] { F, S }, new[] { Y }, "choices");
        Assert.Equal("choices", automaton.Name);
        Assert.False(automaton.IsEmpty(out var prefix, out var cycle));
        Assert.Equal(Binary, prefix);
        Assert.Equal(new[] { C, B }, cycle);
        Assert.True(automaton.AcceptsLasso(prefix, cycle));
        Assert.True(automaton.AcceptsLasso(new[] { A }, new[] { B, C }));
        Assert.False(automaton.AcceptsLasso(None, new[] { A }));
        Assert.False(automaton.AcceptsLasso(prefix, new[] { B, C }));
    }

    /// <summary>Acceptance may require multiple periods or a finite transient in the periodic suffix.</summary>
    [Fact]
    public void PeriodNeedNotReturnInOneIteration()
    {
        var g = BuchiAutomaton.FromDfa(D(S, (S, A, F), (F, A, X), (X, A, F)));
        Assert.True(g.AcceptsLasso(None, new[] { A }));
        Assert.False(g.AcceptsLasso(None, new[] { B }));
        var loop = BuchiAutomaton.FromNfa(N(F, (F, A, F)));
        Assert.False(loop.IsEmpty(out var prefix, out var cycle));
        Assert.Empty(prefix);
        Assert.Equal(new[] { A }, cycle);
        Assert.True(loop.AcceptsLasso(prefix, cycle));
    }

    /// <summary>Visits inside an epsilon path count; silent divergence without letters does not.</summary>
    [Fact]
    public void BuchiEpsilonEliminationPreservesRecurrentVisits()
    {
        var g = BuchiAutomaton.FromNfa(N(S, (S, A, X), (X, Eps, F), (F, Eps, S)));
        Assert.Equal(A, Assert.Single(g.Events));
        Assert.True(g.AcceptsLasso(None, new[] { A }));
        Assert.False(g.IsEmpty(out var prefix, out var cycle));
        Assert.DoesNotContain(Eps, prefix.Concat(cycle));
        Assert.True(g.AcceptsLasso(prefix, cycle));
        Assert.True(BuchiAutomaton.FromNfa(N(F, (F, Eps, F))).IsEmpty());
    }

    private static BuchiAutomaton InfinitelyOften(AbstractEvent wanted, AbstractEvent other) =>
        BuchiAutomaton.FromDfa(D(S, (S, wanted, F), (F, wanted, F), (F, other, S), (S, other, S)));

    /// <summary>GF a and GF b can both hold although the two accepting states never coincide.</summary>
    [Fact]
    public void TwoCopyIntersectionAlternatesAcceptanceObligations()
    {
        var a = InfinitelyOften(A, B);
        var b = InfinitelyOften(B, A);
        var both = a.Intersection(b);
        Assert.False(both.IsEmpty(out var prefix, out var cycle));
        Assert.Contains(A, cycle);
        Assert.Contains(B, cycle);
        Assert.True(both.AcceptsLasso(prefix, cycle));
        Assert.True(a.AcceptsLasso(prefix, cycle));
        Assert.True(b.AcceptsLasso(prefix, cycle));
        Assert.True(both.AcceptsLasso(None, Binary));
        Assert.False(both.AcceptsLasso(Binary, new[] { A }));
        Assert.False(both.AcceptsLasso(Binary, new[] { B }));
        for (var bits = 0; bits < 16; ++bits)
        {
            var period = Enumerable.Range(0, 4).Select(i => Binary[(bits >> i) & 1]).ToArray();
            Assert.Equal(bits != 0 && bits != 15, both.AcceptsLasso(None, period));
        }
        var onlyA = BuchiAutomaton.FromNfa(N(F, (F, A, F)));
        Assert.True(onlyA.Intersection(b).IsEmpty());
        Assert.True(b.Intersection(onlyA).IsEmpty());
        Assert.False(onlyA.Intersection(onlyA).IsEmpty());
    }

    /// <summary>Both descending and unwinding the DFS use explicit stacks, including on a long cycle.</summary>
    [Fact]
    public void IterativeTarjanHandlesDeepGraphs()
    {
        const int count = 5000;
        var states = Enumerable.Range(0, count).Select(i => new State($"q{i}")).ToArray();
        var edges = Enumerable.Range(1, count - 1).Select(i => new Transition(states[i - 1], A, states[i])).ToList();
        var last = states[count - 1];
        var chain = new BuchiAutomaton(edges, states[0], new[] { last });
        Assert.True(chain.IsEmpty());
        edges.Add((last, B, states[0]));
        var ring = new BuchiAutomaton(edges, states[0], new[] { last });
        Assert.False(ring.IsEmpty(out var prefix, out var cycle));
        Assert.Equal(count - 1, prefix.Count);
        Assert.Equal(count, cycle.Count);
        Assert.Equal(B, cycle[0]);
        Assert.True(ring.AcceptsLasso(prefix, cycle));
    }

    /// <summary>Null inputs and malformed periods are rejected explicitly.</summary>
    [Fact]
    public void BuchiArgumentChecks()
    {
        var edges = Array.Empty<Transition>();
        var accepting = new[] { F };
        var g = new BuchiAutomaton(edges, S, accepting);
        Assert.Throws<ArgumentNullException>(() => new BuchiAutomaton(null!, S, accepting));
        Assert.Throws<ArgumentNullException>(() => new BuchiAutomaton(edges, (AbstractState)null!, accepting));
        Assert.Throws<ArgumentNullException>(() => new BuchiAutomaton(edges, (AbstractState[])null!, accepting));
        Assert.Throws<ArgumentNullException>(() => new BuchiAutomaton(edges, S, null!));
        Assert.Throws<ArgumentNullException>(() => BuchiAutomaton.FromDfa(null!));
        Assert.Throws<ArgumentNullException>(() => BuchiAutomaton.FromNfa(null!));
        Assert.Throws<ArgumentNullException>(() => g.Intersection(null!));
        Assert.Throws<ArgumentNullException>(() => g.AcceptsLasso(null!, Binary));
        Assert.Throws<ArgumentNullException>(() => g.AcceptsLasso(None, null!));
        Assert.Throws<ArgumentException>(() => g.AcceptsLasso(None, None));
        Assert.Throws<ArgumentException>(() => g.AcceptsLasso(None, new[] { Eps }));
        Assert.Throws<ArgumentException>(() => g.AcceptsLasso(new AbstractEvent[] { null! }, Binary));
    }
}
