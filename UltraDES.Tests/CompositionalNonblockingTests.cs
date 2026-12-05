using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Compositional nonblocking verification (Flordal &amp; Malik 2009): the answer must equal the monolithic
/// IsConflicting and an explicit synchronous-product reference, on random modular systems and textbook examples.
/// </summary>
[Trait("Area", "CompositionalNonblocking")]
public class CompositionalNonblockingTests
{
    private static readonly AbstractEvent[] Pool =
        "a b c d e f g h".Split(' ').Select(n => (AbstractEvent)new Event(n, Controllability.Controllable)).ToArray();

    /// <summary>Explicit product BFS: conflicting iff some reachable product state cannot reach a marked one.</summary>
    private static bool RefConflicting(IReadOnlyList<DFA> gs)
    {
        if (gs.Any(g => g.InitialState == null || g.Size == 0)) return true;
        var maps = gs.Select(BuildTransitionMap).ToArray();
        var alph = gs.Select(g => new HashSet<AbstractEvent>(g.Events)).ToArray();
        var events = alph.SelectMany(a => a).Distinct().ToArray();
        string Key(AbstractState[] t) => string.Join("|", t.Select(s => s.ToString()));
        var start = gs.Select(g => g.InitialState!).ToArray();
        var nodes = new Dictionary<string, AbstractState[]> { [Key(start)] = start };
        var succ = new Dictionary<string, List<string>>();
        var queue = new Queue<AbstractState[]>(new[] { start });
        while (queue.Count > 0)
        {
            var t = queue.Dequeue(); var k = Key(t); succ[k] = new List<string>();
            foreach (var e in events)
            {
                var next = new AbstractState[t.Length]; var ok = true;
                for (var i = 0; i < t.Length && ok; i++)
                {
                    if (!alph[i].Contains(e)) { next[i] = t[i]; continue; }
                    if (maps[i].TryGetValue(t[i], out var o) && o.TryGetValue(e, out var d)) next[i] = d; else ok = false;
                }
                if (!ok) continue;
                var nk = Key(next); succ[k].Add(nk);
                if (!nodes.ContainsKey(nk)) { nodes[nk] = next; queue.Enqueue(next); }
            }
        }
        var good = new HashSet<string>(nodes.Where(n => n.Value.All(s => s.IsMarked)).Select(n => n.Key));
        bool changed;
        do
        {
            changed = false;
            foreach (var k in nodes.Keys)
                if (!good.Contains(k) && succ[k].Any(good.Contains)) { good.Add(k); changed = true; }
        } while (changed);
        return good.Count != nodes.Count;
    }

    private static List<DFA> RandomSystem(int seed)
    {
        var rng = new Random(seed);
        var count = rng.Next(2, 5);
        var list = new List<DFA>();
        for (var i = 0; i < count; i++)
        {
            // each component uses a random subset of 3-4 events of the pool: some shared, some local
            var evs = Pool.OrderBy(_ => rng.Next()).Take(rng.Next(3, 5)).ToArray();
            list.Add(BuildRandomDfa(rng, evs, $"C{seed}_{i}", 2, 4, 0.55, 0.45, ensureInitialMarked: rng.Next(2) == 0));
        }
        return list;
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 150).Select(i => new object[] { 20261206 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomModularSystems_MatchMonolithicAndReference(int seed)
    {
        var sys = RandomSystem(seed);
        var expected = RefConflicting(sys);
        Assert.Equal(expected, DFA.IsConflicting(RandomSystem(seed)));
        Assert.Equal(expected, DFA.IsConflictingCompositional(sys, out var largest));
        Assert.True(largest >= 1);
        Assert.Equal(expected, DFA.IsConflictingCompositional(RandomSystem(seed)));
    }

    public static IEnumerable<object[]> LargerSeeds() => Enumerable.Range(0, 40).Select(i => new object[] { 4242000 + i });

    /// <summary>5-6 components of 3-5 states, more local events: abstraction rules get real work to do.</summary>
    [Theory, MemberData(nameof(LargerSeeds))]
    public void LargerRandomModularSystems_MatchMonolithic(int seed)
    {
        List<DFA> Build()
        {
            var rng = new Random(seed);
            var list = new List<DFA>();
            var count = rng.Next(5, 7);
            for (var i = 0; i < count; i++)
            {
                var evs = Pool.OrderBy(_ => rng.Next()).Take(3).Append(new Event($"loc{i}", Controllability.Uncontrollable)).ToArray();
                list.Add(BuildRandomDfa(rng, evs, $"K{seed}_{i}", 3, 5, 0.6, 0.4, ensureInitialMarked: rng.Next(3) > 0));
            }
            return list;
        }
        Assert.Equal(DFA.IsConflicting(Build()), DFA.IsConflictingCompositional(Build()));
    }

    [Fact]
    public void RandomOutcomes_AreNotAllTheSame()
    {
        var results = Seeds().Select(o => RefConflicting(RandomSystem((int)o[0]))).ToList();
        Assert.Contains(true, results);
        Assert.Contains(false, results);
    }

    [Fact]
    public void WonhamSmallFactory_IsNonblocking()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var sys = new[] { f.M1, f.M2, f.Buffer };
        Assert.False(RefConflicting(sys));
        Assert.False(DFA.IsConflictingCompositional(sys));
    }

    [Fact]
    public void TwoUsersTwoResourcesInOppositeOrder_Deadlock()
    {
        // user i takes r1/r2 in opposite orders, then releases both; resources are mutexes
        Event a1 = new("a1", Controllability.Controllable), b1 = new("b1", Controllability.Controllable), r1 = new("rel1", Controllability.Controllable);
        Event a2 = new("a2", Controllability.Controllable), b2 = new("b2", Controllability.Controllable), r2 = new("rel2", Controllability.Controllable);
        State u0 = new("u0", Marking.Marked), u1 = new("u1"), u2 = new("u2");
        State v0 = new("v0", Marking.Marked), v1 = new("v1"), v2 = new("v2");
        State x0 = new("x0", Marking.Marked), x1 = new("x1");
        State y0 = new("y0", Marking.Marked), y1 = new("y1");
        var user1 = new DFA(new Transition[] { (u0, a1, u1), (u1, b1, u2), (u2, r1, u0) }, u0, "U1");  // takes A then B
        var user2 = new DFA(new Transition[] { (v0, b2, v1), (v1, a2, v2), (v2, r2, v0) }, v0, "U2");  // takes B then A
        var resA = new DFA(new Transition[] { (x0, a1, x1), (x0, a2, x1), (x1, r1, x0), (x1, r2, x0) }, x0, "RA");
        var resB = new DFA(new Transition[] { (y0, b1, y1), (y0, b2, y1), (y1, r1, y0), (y1, r2, y0) }, y0, "RB");
        var sys = new[] { user1, user2, resA, resB };
        Assert.True(RefConflicting(sys));
        Assert.True(DFA.IsConflicting(sys));
        Assert.True(DFA.IsConflictingCompositional(sys));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void TransferLine_OfMachinesAndUnitBuffers_IsNonblocking_AndStaysSmall(int machines)
    {
        // M_i: I -s_i-> W -f_i-> I ; buffer B_i (between M_i and M_{i+1}): E -f_i-> F -s_{i+1}-> E
        var s = Enumerable.Range(0, machines).Select(i => new Event($"s{i}", Controllability.Controllable)).ToArray();
        var f = Enumerable.Range(0, machines).Select(i => new Event($"f{i}", Controllability.Uncontrollable)).ToArray();
        var sys = new List<DFA>();
        for (var i = 0; i < machines; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}");
            sys.Add(new DFA(new Transition[] { (idle, s[i], work), (work, f[i], idle) }, idle, $"M{i}"));
            if (i + 1 < machines)
            {
                State e = new($"E{i}", Marking.Marked), full = new($"F{i}");
                sys.Add(new DFA(new Transition[] { (e, f[i], full), (full, s[i + 1], e) }, e, $"B{i}"));
            }
        }
        Assert.False(DFA.IsConflicting(sys));
        Assert.False(DFA.IsConflictingCompositional(sys, out var largest));
        var monolithic = DFA.ParallelComposition(sys).States.Count();
        if (machines >= 6) Assert.True(largest < monolithic, $"largest intermediate {largest} vs monolithic {monolithic}");
    }

    [Fact]
    public void EdgeCases_FollowIsConflicting()
    {
        State p = new("p", Marking.Marked), q = new("q");
        var ev = (Event)Pool[0];
        var ok = new DFA(new Transition[] { (p, ev, p) }, p, "Ok");
        var noMarked = new DFA(new Transition[] { (q, ev, q) }, q, "NoMarked");
        Assert.Throws<ArgumentNullException>(() => DFA.IsConflictingCompositional(null!));
        Assert.Throws<ArgumentNullException>(() => DFA.IsConflictingCompositional(new DFA[] { ok, null! }));
        Assert.Throws<InvalidOperationException>(() => DFA.IsConflictingCompositional(Array.Empty<DFA>()));
        Assert.False(DFA.IsConflictingCompositional(new[] { ok }));
        Assert.True(DFA.IsConflictingCompositional(new[] { ok, noMarked }));
        Assert.Equal(DFA.IsConflicting(new[] { ok, noMarked }), DFA.IsConflictingCompositional(new[] { ok, noMarked }));
    }
}
