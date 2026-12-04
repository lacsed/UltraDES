using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// CompositionalModularSupervisor must give exactly the closed loop of MonolithicSupervisor: the synchronous composition
/// of the returned supervisors has the same generated and marked languages as the monolithic supervisor.
/// </summary>
[Trait("Area", "CompositionalSynthesis")]
public class CompositionalSynthesisTests
{
    private static bool IsEmptyDfa(DFA g) => g.Size == 0 || g.InitialState == null;

    /// <summary>Asserts L and Lm equality between the conjunction of the modular supervisors and the monolithic one.</summary>
    private static CompositionalSynthesisStatistics AssertSameClosedLoop(Func<List<DFA>> plants, Func<List<DFA>> specs)
    {
        var mono = DFA.MonolithicSupervisor(plants(), specs());
        var modular = DFA.CompositionalModularSupervisor(plants(), specs(), out var stats).ToList();
        Assert.NotEmpty(modular);
        Assert.Equal(modular.Count, stats.FinalModules);
        var conj = modular.Count == 1 ? modular[0] : DFA.ParallelComposition(modular);
        var monoEmpty = IsEmptyDfa(mono) || !mono.MarkedStates.Any();
        var conjEmpty = IsEmptyDfa(conj) || !conj.MarkedStates.Any();
        Assert.Equal(monoEmpty, conjEmpty);
        if (!monoEmpty)
        {
            Assert.True(AreLanguageEquivalent(mono, conj), "closed loop differs from MonolithicSupervisor");
            Assert.False(DFA.IsConflicting(modular));
        }
        return stats;
    }

    // ------------------------------------------------------------ classic examples

    [Fact]
    public void WonhamSmallFactory_BufferSpecification_NoMergeNeeded()
    {
        static List<DFA> Plants() { var f = ClassicPlants.WonhamSmallFactory(); return new() { f.M1, f.M2 }; }
        static List<DFA> Specs() { var f = ClassicPlants.WonhamSmallFactory(); return new() { f.Buffer }; }
        var stats = AssertSameClosedLoop(Plants, Specs);
        Assert.Equal(0, stats.Merges);
    }

    internal static (List<DFA> plants, List<DFA> specs) TransferLine(int n, int capacity)
    {
        var s = Enumerable.Range(0, n).Select(i => new Event($"s{i}", Controllability.Controllable)).ToArray();
        var f = Enumerable.Range(0, n).Select(i => new Event($"f{i}", Controllability.Uncontrollable)).ToArray();
        var plants = new List<DFA>();
        var specs = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}");
            plants.Add(new DFA(new Transition[] { (idle, s[i], work), (work, f[i], idle) }, idle, $"M{i}"));
            if (i + 1 < n)
            {
                var b = Enumerable.Range(0, capacity + 1).Select(k => new State($"B{i}_{k}", k == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
                var ts = new List<Transition>();
                for (var k = 0; k < capacity; k++) { ts.Add((b[k], f[i], b[k + 1])); ts.Add((b[k + 1], s[i + 1], b[k])); }
                specs.Add(new DFA(ts, b[0], $"Buf{i}"));
            }
        }
        return (plants, specs);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    public void TransferLine_IsSolvedModularly_AndEqualsMonolithic(int n, int capacity)
    {
        var stats = AssertSameClosedLoop(() => TransferLine(n, capacity).plants, () => TransferLine(n, capacity).specs);
        Assert.Equal(0, stats.Merges);
        Assert.Equal(n - 1, stats.FinalModules); // every machine is covered by some buffer module
    }

    /// <summary>Machines with breakdown (uncontrollable, local) and repair; buffer specs and a repair-priority spec.</summary>
    [Fact]
    public void MachinesWithBreakdowns_LocalUncontrollableEvents()
    {
        List<DFA> Plants()
        {
            var list = new List<DFA>();
            for (var i = 1; i <= 2; i++)
            {
                State idle = new($"I{i}", Marking.Marked), work = new($"W{i}"), down = new($"D{i}");
                Event st = new($"s{i}", Controllability.Controllable), fi = new($"f{i}", Controllability.Uncontrollable),
                      br = new($"b{i}", Controllability.Uncontrollable), rp = new($"r{i}", Controllability.Controllable);
                list.Add(new DFA(new Transition[] { (idle, st, work), (work, fi, idle), (work, br, down), (down, rp, idle) }, idle, $"M{i}"));
            }
            return list;
        }
        List<DFA> Specs()
        {
            Event f1 = new("f1", Controllability.Uncontrollable), s2 = new("s2", Controllability.Controllable);
            Event b2 = new("b2", Controllability.Uncontrollable), r1 = new("r1", Controllability.Controllable), r2 = new("r2", Controllability.Controllable);
            State e = new("E", Marking.Marked), full = new("F");
            var buffer = new DFA(new Transition[] { (e, f1, full), (full, s2, e) }, e, "Buffer");
            // M2 has repair priority: after b2, r1 is forbidden until r2
            State p0 = new("P0", Marking.Marked), p1 = new("P1");
            var priority = new DFA(new Transition[] { (p0, b2, p1), (p1, r2, p0), (p0, r1, p0), (p0, r2, p0) }, p0, "Priority");
            return new() { buffer, priority };
        }
        AssertSameClosedLoop(Plants, Specs);
    }

    internal static (List<DFA> plants, List<DFA> specs) Philosophers(int n, bool fixedOrder)
    {
        Event Take(int p, int fork) => new($"t{p}_{fork}", Controllability.Controllable);
        var put = Enumerable.Range(0, n).Select(i => new Event($"p{i}", Controllability.Uncontrollable)).ToArray();
        var plants = new List<DFA>();
        var specs = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            var first = i; var second = (i + 1) % n;
            if (fixedOrder && i == n - 1) (first, second) = (second, first);
            State t = new($"T{i}", Marking.Marked), h = new($"H{i}"), e = new($"E{i}");
            plants.Add(new DFA(new Transition[] { (t, Take(i, first), h), (h, Take(i, second), e), (e, put[i], t) }, t, $"P{i}"));
        }
        for (var j = 0; j < n; j++)
        {
            var left = j; var right = (j - 1 + n) % n;
            State free = new($"F{j}", Marking.Marked), byL = new($"F{j}L"), byR = new($"F{j}R");
            specs.Add(new DFA(new Transition[] { (free, Take(left, j), byL), (byL, put[left], free), (free, Take(right, j), byR), (byR, put[right], free) }, free, $"Fork{j}"));
        }
        return (plants, specs);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void DiningPhilosophers_WithDeadlock_NeedsMerging_AndStillEqualsMonolithic(int n)
    {
        var stats = AssertSameClosedLoop(() => Philosophers(n, false).plants, () => Philosophers(n, false).specs);
        Assert.True(stats.Merges >= 1);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void DiningPhilosophers_WithoutDeadlock_IsModular(int n)
    {
        var stats = AssertSameClosedLoop(() => Philosophers(n, true).plants, () => Philosophers(n, true).specs);
        Assert.Equal(0, stats.Merges);
    }

    [Fact]
    public void UncontrollableViolationFromTheInitialState_GivesAnEmptySupervisor()
    {
        State q0 = new("q0", Marking.Marked), q1 = new("q1", Marking.Marked), s0 = new("s0", Marking.Marked), s1 = new("s1");
        Event u = new("u", Controllability.Uncontrollable), a = new("a", Controllability.Controllable);
        List<DFA> Plants() => new() { new DFA(new Transition[] { (q0, u, q1), (q1, a, q0) }, q0, "G") };
        List<DFA> Specs() => new() { new DFA(new Transition[] { (s0, a, s0), (s0, u, s1) }, s0, "E") };
        var mono = DFA.MonolithicSupervisor(Plants(), Specs());
        Assert.True(IsEmptyDfa(mono) || !mono.MarkedStates.Any());
        AssertSameClosedLoop(Plants, Specs);
    }

    [Fact]
    public void PlantsWithoutSpecifications_AreKept_AndTheirBlockingIsRemoved()
    {
        // Plant H can enter a deadlock through a controllable event; nonblocking synthesis must disable it even without specs on H.
        State h0 = new("h0", Marking.Marked), h1 = new("h1"), g0 = new("g0", Marking.Marked), g1 = new("g1");
        Event c = new("c", Controllability.Controllable), d = new("d", Controllability.Controllable), x = new("x", Controllability.Uncontrollable);
        State e0 = new("e0", Marking.Marked);
        List<DFA> Plants() => new() { new DFA(new Transition[] { (h0, c, h1), (h0, d, h0) }, h0, "H"), new DFA(new Transition[] { (g0, x, g1), (g1, x, g0) }, g0, "G") };
        List<DFA> Specs() => new() { new DFA(new Transition[] { (e0, x, e0) }, e0, "E") };
        var stats = AssertSameClosedLoop(Plants, Specs);
        Assert.Equal(2, stats.InitialModules);
    }

    /// <summary>
    /// A plant that shares only an UNCONTROLLABLE event with the module (not with the specification) must be part of the
    /// local plant: B prevents a second u until d, which is what makes A nonblocking. Without B the local problem is empty.
    /// </summary>
    [Fact]
    public void LocalPlant_IsClosedUnderSharedUncontrollableEvents()
    {
        Event u = new("u", Controllability.Uncontrollable), c = new("c", Controllability.Controllable), d = new("d", Controllability.Controllable);
        List<DFA> Plants()
        {
            State a0 = new("a0", Marking.Marked), a1 = new("a1"), a2 = new("a2"), b0 = new("b0", Marking.Marked), b1 = new("b1");
            return new()
            {
                new DFA(new Transition[] { (a0, u, a1), (a1, c, a0), (a1, u, a2) }, a0, "A"),
                new DFA(new Transition[] { (b0, u, b1), (b1, d, b0) }, b0, "B")
            };
        }
        List<DFA> Specs() { State e0 = new("e0", Marking.Marked); return new() { new DFA(new Transition[] { (e0, c, e0) }, e0, "E") }; }
        var mono = DFA.MonolithicSupervisor(Plants(), Specs());
        Assert.False(IsEmptyDfa(mono));
        var stats = AssertSameClosedLoop(Plants, Specs);
        Assert.Equal(1, stats.InitialModules);
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        State q0 = new("q0", Marking.Marked), z = new("z", Marking.Marked);
        Event a = new("a", Controllability.Controllable), other = new("zz", Controllability.Controllable);
        var g = new DFA(new Transition[] { (q0, a, q0) }, q0, "G");
        var foreign = new DFA(new Transition[] { (z, other, z) }, z, "Foreign");
        Assert.Throws<ArgumentNullException>(() => DFA.CompositionalModularSupervisor(null!, new[] { g }));
        Assert.Throws<ArgumentNullException>(() => DFA.CompositionalModularSupervisor(new[] { g }, null!));
        Assert.Throws<ArgumentNullException>(() => DFA.CompositionalModularSupervisor(new[] { g, null! }, Array.Empty<DFA>()));
        Assert.Throws<InvalidOperationException>(() => DFA.CompositionalModularSupervisor(Array.Empty<DFA>(), new[] { g }));
        Assert.Throws<ArgumentException>(() => DFA.CompositionalModularSupervisor(new[] { g }, new[] { foreign }));
    }

    // ------------------------------------------------------------ random systems against MonolithicSupervisor

    private static readonly Event[] Ctrl = Enumerable.Range(0, 6).Select(i => new Event($"c{i}", Controllability.Controllable)).ToArray();
    private static readonly Event[] Unc = Enumerable.Range(0, 6).Select(i => new Event($"u{i}", Controllability.Uncontrollable)).ToArray();

    /// <summary>Random plants (2-3 states, own local uncontrollable event, shared events with a neighbour) and random specs
    /// (2-3 states) over events of 1-2 plants. Deterministic in the seed, so it can be rebuilt for each call.</summary>
    internal static (List<DFA> plants, List<DFA> specs) RandomProblem(int seed)
    {
        var rng = new Random(seed);
        var k = rng.Next(2, 5);
        var alphabets = new List<List<AbstractEvent>>();
        for (var i = 0; i < k; i++)
        {
            var evs = new List<AbstractEvent> { Ctrl[i], Unc[i] };                 // local controllable + local uncontrollable
            if (i + 1 < k) evs.Add(rng.Next(2) == 0 ? Ctrl[i + 1] : Unc[i + 1]);   // shared with the next plant
            alphabets.Add(evs);
        }
        var plants = alphabets.Select((evs, i) => BuildRandomDfa(rng, evs.ToArray(), $"G{seed}_{i}", 2, 3, 0.6, 0.5, ensureInitialMarked: rng.Next(4) > 0)).ToList();
        var used = plants.SelectMany(p => p.Events).Distinct().ToArray();
        var specs = new List<DFA>();
        var nSpecs = rng.Next(1, 4);
        for (var j = 0; j < nSpecs; j++)
        {
            var p = rng.Next(k);
            var pool = plants[p].Events.Concat(p + 1 < k ? plants[p + 1].Events : Enumerable.Empty<AbstractEvent>()).Distinct().OrderBy(_ => rng.Next()).Take(rng.Next(2, 4)).ToArray();
            var spec = BuildRandomDfa(rng, pool, $"E{seed}_{j}", 2, 3, 0.65, 0.5, ensureInitialMarked: true);
            if (spec.Events.Any()) specs.Add(spec);
        }
        if (specs.Count == 0)
        {
            State s0 = new($"E{seed}_x", Marking.Marked);
            specs.Add(new DFA(new Transition[] { (s0, used[0], s0) }, s0, $"E{seed}_x"));
        }
        return (plants, specs);
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 150).Select(i => new object[] { 20261210 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_EqualMonolithic(int seed) =>
        AssertSameClosedLoop(() => RandomProblem(seed).plants, () => RandomProblem(seed).specs);

    [Fact]
    public void RandomProblems_CoverEmptyNonEmptyAndMergeCases()
    {
        int empty = 0, nonEmpty = 0, merged = 0;
        foreach (var o in Seeds())
        {
            var (p, s) = RandomProblem((int)o[0]);
            var mono = DFA.MonolithicSupervisor(p, s);
            if (IsEmptyDfa(mono) || !mono.MarkedStates.Any()) empty++; else nonEmpty++;
            var (p2, s2) = RandomProblem((int)o[0]);
            DFA.CompositionalModularSupervisor(p2, s2, out var stats);
            if (stats.Merges > 0) merged++;
        }
        Assert.True(empty > 0, "no empty case");
        Assert.True(nonEmpty > 0, "no nonempty case");
        Assert.True(merged > 0, "no random case needed a merge");
    }
}
