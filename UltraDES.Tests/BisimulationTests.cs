using UltraDES;
using UltraDES.Bisimulation;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Strong bisimulation and observation equivalence (weak bisimulation, marking as an omega self-loop) checked against
/// a brute-force greatest fixpoint over pairs of states that uses the textbook definition directly
/// (strong moves of one side matched by weak moves of the other; no saturation of both sides, no partition refinement).
/// </summary>
[Trait("Area", "Bisimulation")]
public class BisimulationTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event C = new("c", Controllability.Controllable);
    private static readonly Event T = new("t", Controllability.Uncontrollable);
    private static readonly Event T2 = new("t2", Controllability.Uncontrollable);
    private static readonly HashSet<AbstractEvent> Tau = new() { T, T2 };

    // ------------------------------------------------------------ brute-force reference

    /// <summary>Explicit LTS: nodes are (side, state) so that two automata sharing state objects stay disjoint.</summary>
    private sealed class Lts
    {
        public readonly List<(int side, AbstractState s)> Nodes = new();
        public readonly Dictionary<(int, AbstractState), int> Index = new();
        public readonly List<(int src, AbstractEvent e, int dst)> Edges = new();

        public int Node(int side, AbstractState s)
        {
            if (Index.TryGetValue((side, s), out var i)) return i;
            Index[(side, s)] = Nodes.Count; Nodes.Add((side, s));
            return Nodes.Count - 1;
        }

        public void Add(int side, IEnumerable<AbstractState> states, AbstractState? initial, IEnumerable<Transition> ts)
        {
            if (initial != null) Node(side, initial);
            foreach (var s in states) Node(side, s);
            foreach (var t in ts) Edges.Add((Node(side, t.Origin), t.Trigger, Node(side, t.Destination)));
        }

        public bool Marked(int i) => Nodes[i].s.IsMarked;
    }

    private static Lts Of(DFA g, int side = 0, Lts? into = null)
    {
        var l = into ?? new Lts();
        l.Add(side, g.States, g.InitialState, g.Transitions);
        return l;
    }

    private static Lts Of(NFA g, int side = 0, Lts? into = null)
    {
        var l = into ?? new Lts();
        l.Add(side, g.Transitions.SelectMany(t => new[] { t.Origin, t.Destination }), g.InitialState, g.Transitions);
        return l;
    }

    private static readonly AbstractEvent Omega = new Event("__omega__", Controllability.Controllable);

    /// <summary>Largest (weak if tau != null) bisimulation as a boolean matrix.</summary>
    private static bool[,] RefRelation(Lts l, HashSet<AbstractEvent>? tau)
    {
        var n = l.Nodes.Count;
        var moves = Enumerable.Range(0, n).Select(_ => new List<(AbstractEvent e, int d)>()).ToArray();
        foreach (var (s, e, d) in l.Edges) moves[s].Add((tau != null && tau.Contains(e) ? null! : e, d)); // null = tau
        if (tau != null)
            for (var i = 0; i < n; i++) if (l.Marked(i)) moves[i].Add((Omega, i));

        // weak targets: closure(i) = tau*(i); weak(i, e) = closure(step(closure(i), e))
        HashSet<int> Closure(IEnumerable<int> seeds)
        {
            var set = new HashSet<int>(seeds); var q = new Queue<int>(set);
            while (q.Count > 0) foreach (var (e, d) in moves[q.Dequeue()]) if (e == null && set.Add(d)) q.Enqueue(d);
            return set;
        }
        HashSet<int> Answers(int y, AbstractEvent? e)
        {
            if (tau == null) return new HashSet<int>(moves[y].Where(m => m.e.Equals(e)).Select(m => m.d));
            var c = Closure(new[] { y });
            return e == null ? c : Closure(c.SelectMany(z => moves[z].Where(m => m.e != null && m.e.Equals(e)).Select(m => m.d)));
        }

        var r = new bool[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                r[i, j] = tau != null || l.Marked(i) == l.Marked(j);
        bool changed;
        do
        {
            changed = false;
            for (var i = 0; i < n; i++)
                for (var j = 0; j < n; j++)
                {
                    if (!r[i, j]) continue;
                    var ok = moves[i].All(m => Answers(j, m.e).Any(y => r[m.d, y]))
                          && moves[j].All(m => Answers(i, m.e).Any(x => r[x, m.d]));
                    if (!ok) { r[i, j] = false; r[j, i] = false; changed = true; }
                }
        } while (changed);
        return r;
    }

    private static HashSet<string> RefClasses(Lts l, HashSet<AbstractEvent>? tau)
    {
        var r = RefRelation(l, tau);
        var n = l.Nodes.Count;
        return new HashSet<string>(Enumerable.Range(0, n)
            .Select(i => string.Join(",", Enumerable.Range(0, n).Where(j => r[i, j]).Select(j => l.Nodes[j].s.ToString()).OrderBy(x => x, StringComparer.Ordinal))));
    }

    private static HashSet<string> Classes(List<HashSet<AbstractState>> p) =>
        new(p.Select(b => string.Join(",", b.Select(s => s.ToString()).OrderBy(x => x, StringComparer.Ordinal))));

    private static bool RefEquivalent(Lts l, AbstractState i1, AbstractState i2, HashSet<AbstractEvent>? tau) =>
        RefRelation(l, tau)[l.Index[(0, i1)], l.Index[(1, i2)]];

    // ------------------------------------------------------------ random generators

    private static NFA RandomNfa(Random rng, string name, AbstractEvent[] events, int maxStates = 5)
    {
        var n = rng.Next(2, maxStates + 1);
        var st = Enumerable.Range(0, n).Select(i => (AbstractState)new State($"{name}_{i}", rng.NextDouble() < 0.35 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var ts = new List<Transition>();
        for (var s = 0; s < n; s++)
            foreach (var e in events)
            {
                var k = rng.NextDouble() < 0.5 ? 0 : rng.Next(1, 3);
                foreach (var d in Enumerable.Range(0, k).Select(_ => rng.Next(n)).Distinct())
                    ts.Add(new Transition(st[s], e, st[d]));
            }
        if (ts.Count == 0) ts.Add(new Transition(st[0], events[0], st[0]));
        return new NFA(ts, st[0], name);
    }

    /// <summary>Unfolds a DFA (copy each state twice, alternating copies) to get a different but bisimilar automaton.</summary>
    private static DFA Doubled(DFA g)
    {
        var map = g.States.ToDictionary(s => s, s => new[] { (AbstractState)new State(s + "#0", s.IsMarked ? Marking.Marked : Marking.Unmarked), new State(s + "#1", s.IsMarked ? Marking.Marked : Marking.Unmarked) });
        var ts = g.Transitions.SelectMany(t => new[] { new Transition(map[t.Origin][0], t.Trigger, map[t.Destination][1]), new Transition(map[t.Origin][1], t.Trigger, map[t.Destination][0]) });
        return new DFA(ts, map[g.InitialState!][0], g.Name + "x2");
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 60).Select(i => new object[] { 20261205 + i });

    // ------------------------------------------------------------ random differential tests

    [Theory, MemberData(nameof(Seeds))]
    public void Dfa_StrongBisimulation_MatchesBruteForce_AndLanguageEquivalence(int seed)
    {
        var rng = new Random(seed);
        var g = BuildRandomDfa(rng, new AbstractEvent[] { A, B }, $"G{seed}", 2, 6, 0.5, 0.4);
        var h = rng.Next(2) == 0 ? Doubled(g) : BuildRandomDfa(rng, new AbstractEvent[] { A, B }, $"H{seed}", 2, 6, 0.5, 0.4);

        Assert.Equal(RefClasses(Of(g), null), Classes(g.BisimulationPartition()));
        var expected = RefEquivalent(Of(h, 1, Of(g)), g.InitialState!, h.InitialState!, null);
        Assert.Equal(expected, g.IsBisimilarTo(h));
        Assert.Equal(AreLanguageEquivalent(g.AccessiblePart, h.AccessiblePart), g.IsBisimilarTo(h));
        Assert.True(g.IsBisimilarTo(Doubled(g)));

        var q = g.BisimulationQuotient();
        Assert.True(RefEquivalent(Of(q, 1, Of(g)), g.InitialState!, q.InitialState!, null));
        Assert.Equal(g.BisimulationPartition().Count, q.States.Count());
        Assert.True(AreLanguageEquivalent(g.Minimal, q.Minimal));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void Nfa_StrongBisimulation_MatchesBruteForce(int seed)
    {
        var rng = new Random(seed);
        var g = RandomNfa(rng, $"N{seed}", new AbstractEvent[] { A, B });
        var h = RandomNfa(rng, $"M{seed}", new AbstractEvent[] { A, B });

        Assert.Equal(RefClasses(Of(g), null), Classes(g.BisimulationPartition()));
        Assert.Equal(RefEquivalent(Of(h, 1, Of(g)), g.InitialState, h.InitialState, null), g.IsBisimilarTo(h));

        var q = g.BisimulationQuotient();
        Assert.True(RefEquivalent(Of(q, 1, Of(g)), g.InitialState, q.InitialState, null));
        Assert.True(g.IsBisimilarTo(q));
        // the quotient is already minimal: no two of its states are bisimilar
        Assert.Equal(Of(q).Nodes.Count, q.BisimulationPartition().Count);
    }

    [Theory, MemberData(nameof(Seeds))]
    public void Nfa_ObservationEquivalence_MatchesBruteForce(int seed)
    {
        var rng = new Random(seed);
        var g = RandomNfa(rng, $"N{seed}", new AbstractEvent[] { A, B, T, T2 });
        var h = rng.Next(2) == 0 ? g.ObservationEquivalenceQuotient(Tau) : RandomNfa(rng, $"M{seed}", new AbstractEvent[] { A, T });

        Assert.Equal(RefClasses(Of(g), Tau), Classes(g.ObservationEquivalencePartition(Tau)));
        Assert.Equal(RefEquivalent(Of(h, 1, Of(g)), g.InitialState, h.InitialState, Tau), g.IsObservationallyEquivalentTo(h, Tau));

        var q = g.ObservationEquivalenceQuotient(Tau);
        Assert.True(RefEquivalent(Of(q, 1, Of(g)), g.InitialState, q.InitialState, Tau));
        // strong bisimilarity implies observation equivalence
        if (g.IsBisimilarTo(h)) Assert.True(g.IsObservationallyEquivalentTo(h, Tau));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void Dfa_ObservationEquivalence_MatchesBruteForce(int seed)
    {
        var rng = new Random(seed);
        var g = BuildRandomDfa(rng, new AbstractEvent[] { A, B, T }, $"G{seed}", 2, 6, 0.5, 0.4);
        Assert.Equal(RefClasses(Of(g), Tau), Classes(g.ObservationEquivalencePartition(Tau)));
        var q = g.ObservationEquivalenceQuotient(Tau);
        Assert.True(RefEquivalent(Of(q, 1, Of(g)), g.InitialState!, q.InitialState, Tau));
        // with no unobservable events, observation equivalence is strong bisimulation
        Assert.Equal(Classes(g.BisimulationPartition()), Classes(g.ObservationEquivalencePartition(new HashSet<AbstractEvent>())));
    }

    public static IEnumerable<object[]> LargerSeeds() => Enumerable.Range(0, 25).Select(i => new object[] { 777000 + i });

    /// <summary>Bigger NFAs (8-14 states, 3 events) exercise the splitter bookkeeping of the partition refinement.</summary>
    [Theory, MemberData(nameof(LargerSeeds))]
    public void LargerNfas_PartitionsMatchBruteForce(int seed)
    {
        var rng = new Random(seed);
        var g = RandomNfa(rng, $"L{seed}", new AbstractEvent[] { A, B, T }, 14);
        // glue a bisimilar copy so that big non-trivial blocks exist
        var copy = new NFA(g.Transitions.Select(t => new Transition(new State(t.Origin + "'", t.Origin.IsMarked ? Marking.Marked : Marking.Unmarked), t.Trigger,
            new State(t.Destination + "'", t.Destination.IsMarked ? Marking.Marked : Marking.Unmarked))), g.InitialState, "copy");
        var joined = new NFA(g.Transitions.Concat(copy.Transitions).Append(new Transition(g.InitialState, C, new State(g.InitialState + "'", g.InitialState.IsMarked ? Marking.Marked : Marking.Unmarked))), g.InitialState, "joined");
        Assert.Equal(RefClasses(Of(joined), null), Classes(joined.BisimulationPartition()));
        Assert.Equal(RefClasses(Of(joined), Tau), Classes(joined.ObservationEquivalencePartition(Tau)));
    }

    // ------------------------------------------------------------ literature examples

    [Fact]
    public void Milner_ABplusAC_IsTraceEquivalentButNotBisimilarTo_AthenBplusC()
    {
        // a.(b + c) versus a.b + a.c
        State p0 = new("p0"), p1 = new("p1"), p2 = new("p2", Marking.Marked);
        State q0 = new("q0"), q1 = new("q1"), q2 = new("q2"), q3 = new("q3", Marking.Marked);
        var left = new NFA(new Transition[] { (p0, A, p1), (p1, B, p2), (p1, C, p2) }, p0, "L");
        var right = new NFA(new Transition[] { (q0, A, q1), (q0, A, q2), (q1, B, q3), (q2, C, q3) }, q0, "R");
        Assert.False(left.IsBisimilarTo(right));
        Assert.False(left.IsObservationallyEquivalentTo(right, new HashSet<AbstractEvent>()));
        Assert.True(AreLanguageEquivalent(left.Determinize, right.Determinize));
    }

    [Fact]
    public void Milner_ATauB_IsObservationallyEquivalentTo_AB_ButNotBisimilar()
    {
        State p0 = new("p0"), p1 = new("p1"), p2 = new("p2"), p3 = new("p3", Marking.Marked);
        State q0 = new("q0"), q1 = new("q1"), q2 = new("q2", Marking.Marked);
        var left = new NFA(new Transition[] { (p0, A, p1), (p1, T, p2), (p2, B, p3) }, p0, "a.t.b");
        var right = new NFA(new Transition[] { (q0, A, q1), (q1, B, q2) }, q0, "a.b");
        Assert.True(left.IsObservationallyEquivalentTo(right, Tau));
        Assert.False(left.IsBisimilarTo(right));
        var quotient = left.ObservationEquivalenceQuotient(Tau);
        Assert.True(quotient.IsObservationallyEquivalentTo(right, Tau));
        Assert.Equal(3, Of(quotient).Nodes.Count); // p1 and p2 merged
    }

    [Fact]
    public void Milner_TauAplusB_IsNotObservationallyEquivalentTo_AplusB()
    {
        // t.a + b can silently discard b; a + b cannot.
        State p0 = new("p0"), p1 = new("p1"), p2 = new("p2", Marking.Marked);
        State q0 = new("q0"), q2 = new("q2", Marking.Marked);
        var left = new NFA(new Transition[] { (p0, T, p1), (p1, A, p2), (p0, B, p2) }, p0, "t.a+b");
        var right = new NFA(new Transition[] { (q0, A, q2), (q0, B, q2) }, q0, "a+b");
        Assert.False(left.IsObservationallyEquivalentTo(right, Tau));
    }

    [Fact]
    public void Marking_IsAnOmegaSelfLoop_ForObservationEquivalence()
    {
        // x (unmarked) -t-> y (marked), y loops on a  ~  m (marked) loops on a
        State x = new("x"), y = new("y", Marking.Marked), m = new("m", Marking.Marked), u = new("u");
        var left = new NFA(new Transition[] { (x, T, y), (y, A, y) }, x, "L");
        var right = new NFA(new Transition[] { (m, A, m) }, m, "R");
        var unmarked = new NFA(new Transition[] { (u, A, u) }, u, "U");
        Assert.True(left.IsObservationallyEquivalentTo(right, Tau));
        Assert.False(left.IsBisimilarTo(right));
        Assert.False(right.IsObservationallyEquivalentTo(unmarked, Tau));
        Assert.False(right.IsBisimilarTo(unmarked));
    }

    [Fact]
    public void SharedStateObjects_AreKeptApartInTheDisjointUnion()
    {
        State s0 = new("s0"), s1 = new("s1", Marking.Marked);
        var g = new DFA(new Transition[] { (s0, A, s1) }, s0, "G");
        var h = new DFA(new Transition[] { (s0, A, s1), (s1, B, s0) }, s0, "H");
        Assert.False(g.IsBisimilarTo(h));
        Assert.True(g.IsBisimilarTo(g));
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        State s0 = new("s0");
        var g = new DFA(new Transition[] { (s0, A, s0) }, s0, "G");
        var n = new NFA(new Transition[] { (s0, A, s0) }, s0, "N");
        Assert.Throws<ArgumentNullException>(() => BisimulationAlgorithms.BisimulationPartition((DFA)null!));
        Assert.Throws<ArgumentNullException>(() => g.IsBisimilarTo((DFA)null!));
        Assert.Throws<ArgumentNullException>(() => n.ObservationEquivalenceQuotient(null!));
    }
}
