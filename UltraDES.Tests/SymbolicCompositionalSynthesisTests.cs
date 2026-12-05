using UltraDES;
using UltraDES.Symbolic;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// CompositionalModularSymbolicSupervisor (every module and merge synthesised symbolically, symbolic conflict checks) must give
/// the closed loop of MonolithicSupervisor and take exactly the same merge decisions as the explicit CompositionalModularSupervisor;
/// SymbolicSupervisor.IsConflicting must agree with DeterministicFiniteAutomaton.IsConflicting on the explicit conversions.
/// </summary>
[Trait("Area", "SymbolicSynthesis")]
public class SymbolicCompositionalSynthesisTests
{
    private static bool IsEmptyDfa(DFA g) => g.Size == 0 || g.InitialState == null || !g.MarkedStates.Any();

    private static IReadOnlyList<SymbolicSupervisor> AssertSameAsMonolithicAndExplicit(Func<(List<DFA>, List<DFA>)> build)
    {
        var (p1, s1) = build();
        var mono = DFA.MonolithicSupervisor(p1, s1);
        var (p2, s2) = build();
        DFA.CompositionalModularSupervisor(p2, s2, out var explicitStats);
        var (p3, s3) = build();
        var mods = DFA.CompositionalModularSymbolicSupervisor(p3, s3, null, out var st);

        Assert.Equal(explicitStats.InitialModules, st.InitialModules);
        Assert.Equal(explicitStats.FinalModules, st.FinalModules);
        Assert.Equal(explicitStats.Merges, st.Merges);
        Assert.Equal(explicitStats.ConflictChecks, st.ConflictChecks);
        Assert.Equal(explicitStats.TotalSupervisorStates, st.TotalSupervisorStates);
        Assert.Equal(explicitStats.LargestSupervisorStates, st.LargestSupervisorStates);
        Assert.Equal(mods.Count, st.FinalModules);

        var monoEmpty = IsEmptyDfa(mono);
        var symEmpty = mods.Count == 1 && mods[0].IsEmpty;
        Assert.Equal(monoEmpty, symEmpty);
        if (!monoEmpty)
        {
            Assert.DoesNotContain(mods, m => m.IsEmpty);
            var dfas = mods.Select(m => m.ToDeterministicFiniteAutomaton()).ToList();
            var conj = dfas.Count == 1 ? dfas[0] : DFA.ParallelComposition(dfas);
            Assert.True(AreLanguageEquivalent(mono, conj), "closed loop differs from MonolithicSupervisor");
            Assert.False(SymbolicSupervisor.IsConflicting(mods));
        }
        return mods;
    }

    [Fact]
    public void WonhamSmallFactory() =>
        AssertSameAsMonolithicAndExplicit(() => { var f = ClassicPlants.WonhamSmallFactory(); return (new() { f.M1, f.M2 }, new() { f.Buffer }); });

    [Theory]
    [InlineData(3, 1)]
    [InlineData(6, 2)]
    public void TransferLine_StaysModular(int n, int capacity)
    {
        var mods = AssertSameAsMonolithicAndExplicit(() => CompositionalSynthesisTests.TransferLine(n, capacity));
        Assert.Equal(n - 1, mods.Count);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void PhilosophersWithDeadlock_AreMerged(int n)
    {
        var mods = AssertSameAsMonolithicAndExplicit(() => CompositionalSynthesisTests.Philosophers(n, false));
        Assert.Single(mods);
    }

    [Fact]
    public void ClusterTool_IsMerged() => AssertSameAsMonolithicAndExplicit(() => SymbolicSynthesisTests.ClusterTool(3));

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 150).Select(i => new object[] { 20261210 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_EqualMonolithicAndExplicitVariant(int seed) =>
        AssertSameAsMonolithicAndExplicit(() => CompositionalSynthesisTests.RandomProblem(seed));

    [Fact]
    public void PlantWithAnEmptyAlphabet_GetsItsOwnModule()
    {
        // regression (seed 20261847: plant G_2 has one state and no event): its module used to have no plant at all and
        // MonolithicSupervisor threw "Sequence contains no elements" in both the explicit and the symbolic variant
        AssertSameAsMonolithicAndExplicit(() => CompositionalSynthesisTests.RandomProblem(20261847));
        var (p, s) = CompositionalSynthesisTests.TransferLine(2, 1);
        var idle = new DFA(Array.Empty<(AbstractState, AbstractEvent, AbstractState)>(), new State("idle", Marking.Marked), "Idle");
        AssertSameAsMonolithicAndExplicit(() => (p.Append(idle).ToList(), s));
    }

    public static IEnumerable<object[]> ConflictSeeds() => Enumerable.Range(0, 80).Select(i => new object[] { 990000 + i });

    [Theory, MemberData(nameof(ConflictSeeds))]
    public void SymbolicConflictCheck_AgreesWithExplicitIsConflicting(int seed)
    {
        // Local supervisors of random problems: each specification with all plants, synthesised symbolically.
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var r = new Random(seed);
        var sups = s.Select(spec => DFA.SymbolicMonolithicSupervisor(p.Where(_ => r.Next(3) > 0).DefaultIfEmpty(p[0]).ToList(), new[] { spec }))
                    .Where(x => !x.IsEmpty).ToList();
        if (sups.Count == 0) return;
        var dfas = sups.Select(x => x.ToDeterministicFiniteAutomaton()).ToList();
        var expected = DFA.IsConflicting(dfas);
        Assert.Equal(expected, SymbolicSupervisor.IsConflicting(sups, out var reachable));
        Assert.True(reachable >= 1);
    }

    [Fact]
    public void SymbolicConflictCheck_DetectsTheTwoUsersTwoResourcesDeadlock()
    {
        Event a1 = new("a1", Controllability.Controllable), b1 = new("b1", Controllability.Controllable),
              a2 = new("a2", Controllability.Controllable), b2 = new("b2", Controllability.Controllable),
              r1 = new("r1", Controllability.Controllable), r2 = new("r2", Controllability.Controllable);
        // user 1 takes A then B and releases both (r1); user 2 takes B then A (r2): each alone is fine, together they deadlock.
        State u0 = new("u0", Marking.Marked), u1 = new("u1"), u2 = new("u2");
        var user1 = new DFA(new Transition[] { (u0, a1, u1), (u1, b1, u2), (u2, r1, u0) }, u0, "U1");
        State v0 = new("v0", Marking.Marked), v1 = new("v1"), v2 = new("v2");
        var user2 = new DFA(new Transition[] { (v0, b2, v1), (v1, a2, v2), (v2, r2, v0) }, v0, "U2");
        State fa = new("fa", Marking.Marked), ha = new("ha");
        var resA = new DFA(new Transition[] { (fa, a1, ha), (fa, a2, ha), (ha, r1, fa), (ha, r2, fa) }, fa, "A");
        State fb = new("fb", Marking.Marked), hb = new("hb");
        var resB = new DFA(new Transition[] { (fb, b1, hb), (fb, b2, hb), (hb, r1, fb), (hb, r2, fb) }, fb, "B");
        var s1 = DFA.SymbolicMonolithicSupervisor(new[] { user1, user2 }, new[] { resA });
        var s2 = DFA.SymbolicMonolithicSupervisor(new[] { user1, user2 }, new[] { resB });
        Assert.Equal(DFA.IsConflicting(new[] { s1.ToDeterministicFiniteAutomaton(), s2.ToDeterministicFiniteAutomaton() }),
                     SymbolicSupervisor.IsConflicting(new[] { s1, s2 }));
        Assert.True(SymbolicSupervisor.IsConflicting(new[] { s1, s2 }));
        Assert.False(SymbolicSupervisor.IsConflicting(new[] { s1 }));
    }

    // ------------------------------------------------------------ state exclusions in the modular variant

    private static void AssertModularExclusionEqualsMonolithic(List<DFA> p, List<DFA> s, DFA a, AbstractState qa, DFA b, AbstractState qb)
    {
        var options = new SymbolicSynthesisOptions();
        if (qa == a.InitialState && qb == b.InitialState)
        {
            // the initial combination itself is forbidden: nothing is allowed
            options.StateExclusions.Add(new SymbolicStateExclusion((a, qa), (b, qb)));
            var empty = DFA.CompositionalModularSymbolicSupervisor(p, s, options);
            Assert.True(empty.Count == 1 && empty[0].IsEmpty);
            return;
        }
        var mono = DFA.MonolithicSupervisor(p, s.Append(SymbolicSynthesisTests.ExclusionAsSpecification(a, b, qa, qb)).ToList());
        options.StateExclusions.Add(new SymbolicStateExclusion((a, qa), (b, qb)));
        var mods = DFA.CompositionalModularSymbolicSupervisor(p, s, options, out var st);
        Assert.Single(options.StateExclusions); // the caller's options are not changed
        Assert.Equal(mods.Count, st.FinalModules);
        var monoEmpty = IsEmptyDfa(mono);
        Assert.Equal(monoEmpty, mods.Count == 1 && mods[0].IsEmpty);
        if (monoEmpty) return;
        var dfas = mods.Select(m => m.ToDeterministicFiniteAutomaton()).ToList();
        var conj = dfas.Count == 1 ? dfas[0] : DFA.ParallelComposition(dfas);
        Assert.True(AreLanguageEquivalent(mono, conj), "closed loop differs from MonolithicSupervisor with the exclusion as a specification");
        var single = DFA.SymbolicMonolithicSupervisor(p, s, options);
        Assert.Equal(single.ReachableStateCount, (System.Numerics.BigInteger)mono.States.Count());
    }

    [Fact]
    public void StateExclusion_TwoMachinesOfATransferLine_NotWorkingTogether()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(4, 1);
        var w0 = p[0].States.First(q => q != p[0].InitialState);
        var w2 = p[2].States.First(q => q != p[2].InitialState);
        AssertModularExclusionEqualsMonolithic(p, s, p[0], w0, p[2], w2);
    }

    public static IEnumerable<object[]> ExclusionSeeds() => Enumerable.Range(0, 60).Select(i => new object[] { 20261800 + 7 * i });

    [Theory, MemberData(nameof(ExclusionSeeds))]
    public void RandomStateExclusions_EqualMonolithicWithTheEquivalentSpecification(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var r = new Random(seed);
        var all = p.Concat(s).ToList();
        var a = all[r.Next(all.Count)];
        var b = all[r.Next(all.Count)];
        if (a == b) return;
        var qa = a.States.ElementAt(r.Next(a.States.Count()));
        var qb = b.States.ElementAt(r.Next(b.States.Count()));
        AssertModularExclusionEqualsMonolithic(p, s, a, qa, b, qb);
    }

    [Fact]
    public void StateExclusion_OfTheInitialCombination_GivesAnEmptySupervisor()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(3, 1);
        var options = new SymbolicSynthesisOptions();
        options.StateExclusions.Add(new SymbolicStateExclusion((p[0], p[0].InitialState), (p[1], p[1].InitialState)));
        var mods = DFA.CompositionalModularSymbolicSupervisor(p, s, options, out var st);
        Assert.Single(mods);
        Assert.True(mods[0].IsEmpty);
        Assert.Equal(1, st.FinalModules);
    }

    [Fact]
    public void StateExclusion_InvalidArguments_InTheModularVariant()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(2, 1);
        var (q, _) = CompositionalSynthesisTests.TransferLine(2, 1);
        var foreign = new SymbolicSynthesisOptions();
        foreign.StateExclusions.Add(new SymbolicStateExclusion((q[0], q[0].InitialState)));
        Assert.ThrowsAny<ArgumentException>(() => DFA.CompositionalModularSymbolicSupervisor(p, s, foreign));
        var badState = new SymbolicSynthesisOptions();
        badState.StateExclusions.Add(new SymbolicStateExclusion((p[0], new State("nowhere", Marking.Unmarked))));
        Assert.ThrowsAny<ArgumentException>(() => DFA.CompositionalModularSymbolicSupervisor(p, s, badState));
    }
}
