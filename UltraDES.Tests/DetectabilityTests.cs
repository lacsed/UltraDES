using UltraDES;
using UltraDES.Detectability;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Detectability (Shu, Lin &amp; Ying 2007; Shu &amp; Lin 2011) checked against brute-force references that work
/// directly on the state estimates of G (layered estimate sets and greatest fixpoints, no SCCs, no detector).
/// Semantics: infinite observations of G (runs with infinitely many observable events).
/// </summary>
[Trait("Area", "Detectability")]
public class DetectabilityTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);
    private static readonly Event V = new("v", Controllability.Uncontrollable);

    // ------------------------------------------------------------ brute-force reference

    private sealed class Ref
    {
        public readonly List<HashSet<AbstractState>> Est = new();          // reachable nonempty estimates
        public readonly List<List<int>> Succ = new();                       // observer edges
        public readonly HashSet<AbstractState> Live = new();                // states with an infinite observation
        public readonly int Initial;

        public Ref(DFA g, HashSet<AbstractEvent> unobs, IEnumerable<AbstractState>? x0)
        {
            var map = BuildTransitionMap(g);
            var obs = g.Events.Where(e => !unobs.Contains(e)).ToArray();
            var index = new Dictionary<string, int>();
            int Add(HashSet<AbstractState> s)
            {
                var k = Key(s);
                if (index.TryGetValue(k, out var i)) return i;
                index[k] = Est.Count; Est.Add(s); Succ.Add(new List<int>());
                return Est.Count - 1;
            }
            Initial = Add(UR(map, unobs, x0 ?? new[] { g.InitialState! }));
            for (var i = 0; i < Est.Count; i++)
                foreach (var e in obs)
                {
                    var n = Step(map, unobs, Est[i], e);
                    if (n.Count == 0) continue;
                    var j = Add(n);
                    if (!Succ[i].Contains(j)) Succ[i].Add(j);
                }

            // a state has an infinite observation iff it has an observation of length |Q| (pigeonhole)
            var nq = g.States.Count();
            foreach (var x in g.States)
            {
                var layer = new HashSet<AbstractState> { x };
                for (var l = 0; l < nq && layer.Count > 0; l++)
                    layer = new HashSet<AbstractState>(obs.SelectMany(e => Step(map, unobs, layer, e)));
                if (layer.Count > 0) Live.Add(x);
            }
        }

        private bool Extendable(int i) => Est[i].Overlaps(Live);

        public bool Strong()
        {
            var m = Est.Count;
            var layer = new HashSet<int> { Initial };
            for (var n = 1; n <= 3 * m; n++)
            {
                layer = new HashSet<int>(layer.SelectMany(i => Succ[i]));
                if (n > m && layer.Any(i => Extendable(i) && Est[i].Count != 1)) return false;
            }
            return true;
        }

        /// <summary>Greatest fixpoint: nodes satisfying pred that have an infinite path staying in pred.</summary>
        private HashSet<int> InfiniteWithin(Func<int, bool> pred)
        {
            var w = new HashSet<int>(Enumerable.Range(0, Est.Count).Where(pred));
            bool changed;
            do
            {
                changed = false;
                foreach (var i in w.ToList())
                    if (!Succ[i].Any(w.Contains)) { w.Remove(i); changed = true; }
            } while (changed);
            return w;
        }

        public bool Weak() => InfiniteWithin(i => Est[i].Count == 1).Count > 0;          // every observer node is reachable
        public bool StrongPeriodic() => InfiniteWithin(i => Est[i].Count != 1).Count == 0;

        public bool WeakPeriodic()
        {
            for (var s = 0; s < Est.Count; s++)
            {
                if (Est[s].Count != 1) continue;
                var seen = new HashSet<int>(Succ[s]);
                var q = new Queue<int>(seen);
                while (q.Count > 0)
                    foreach (var j in Succ[q.Dequeue()])
                        if (seen.Add(j)) q.Enqueue(j);
                if (seen.Contains(s)) return true;
            }
            return false;
        }
    }

    private static HashSet<AbstractState> UR(Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>> map,
        HashSet<AbstractEvent> unobs, IEnumerable<AbstractState> seeds)
    {
        var set = new HashSet<AbstractState>(seeds);
        var q = new Queue<AbstractState>(set);
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            if (!map.TryGetValue(p, out var o)) continue;
            foreach (var (e, d) in o)
                if (unobs.Contains(e) && set.Add(d)) q.Enqueue(d);
        }
        return set;
    }

    private static HashSet<AbstractState> Step(Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>> map,
        HashSet<AbstractEvent> unobs, IEnumerable<AbstractState> x, AbstractEvent e)
    {
        var next = new List<AbstractState>();
        foreach (var p in UR(map, unobs, x))
            if (map.TryGetValue(p, out var o) && o.TryGetValue(e, out var d)) next.Add(d);
        return UR(map, unobs, next);
    }

    private static string Key(IEnumerable<AbstractState> s) =>
        string.Join(";", s.Select(i => i.ToString()).OrderBy(x => x, StringComparer.Ordinal));

    private static DFA RandomSystem(int seed, out HashSet<AbstractEvent> unobs)
    {
        var rng = new Random(seed);
        var g = BuildRandomDfa(rng, new AbstractEvent[] { A, B, U, V }, $"D{seed}", 2, 6, 0.45, 0.3);
        unobs = rng.Next(3) switch { 0 => new HashSet<AbstractEvent> { U }, 1 => new HashSet<AbstractEvent> { U, V }, _ => new HashSet<AbstractEvent>() };
        return g;
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 80).Select(i => new object[] { 20261204 + i });

    // ------------------------------------------------------------ random differential tests

    [Theory, MemberData(nameof(Seeds))]
    public void AllNotions_MatchBruteForce_DefaultInitialState(int seed)
    {
        var g = RandomSystem(seed, out var unobs);
        var r = new Ref(g, unobs, null);
        Assert.Equal(r.Strong(), g.IsStronglyDetectable(unobs));
        Assert.Equal(r.Weak(), g.IsWeaklyDetectable(unobs));
        Assert.Equal(r.StrongPeriodic(), g.IsStronglyPeriodicallyDetectable(unobs));
        Assert.Equal(r.WeakPeriodic(), g.IsWeaklyPeriodicallyDetectable(unobs));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void AllNotions_MatchBruteForce_UnknownInitialState(int seed)
    {
        var g = RandomSystem(seed, out var unobs);
        var x0 = g.States.ToList();
        var r = new Ref(g, unobs, x0);
        Assert.Equal(r.Strong(), g.IsStronglyDetectable(unobs, x0));
        Assert.Equal(r.Weak(), g.IsWeaklyDetectable(unobs, x0));
        Assert.Equal(r.StrongPeriodic(), g.IsStronglyPeriodicallyDetectable(unobs, x0));
        Assert.Equal(r.WeakPeriodic(), g.IsWeaklyPeriodicallyDetectable(unobs, x0));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void ImplicationsBetweenNotions_Hold(int seed)
    {
        var g = RandomSystem(seed, out var unobs);
        var x0 = g.States.ToList();
        var strong = g.IsStronglyDetectable(unobs, x0);
        var weak = g.IsWeaklyDetectable(unobs, x0);
        var sp = g.IsStronglyPeriodicallyDetectable(unobs, x0);
        var wp = g.IsWeaklyPeriodicallyDetectable(unobs, x0);
        var hasInfinite = new Ref(g, unobs, x0).Live.Count > 0;
        if (strong && hasInfinite) Assert.True(weak);
        if (strong) Assert.True(sp);
        if (weak) Assert.True(wp);
        if (sp && hasInfinite) Assert.True(wp);
    }

    [Theory, MemberData(nameof(Seeds))]
    public void Detector_IsPolynomial_AndConsistentWithEstimates(int seed)
    {
        var g = RandomSystem(seed, out var unobs);
        var det = g.CreateDetector(unobs, g.States);
        var n = g.States.Count();
        var states = det.Transitions.SelectMany(t => new[] { t.Origin, t.Destination }).Append(det.InitialState).Distinct().ToList();
        Assert.True(states.Count <= 1 + n + n * (n - 1) / 2);
        Assert.All(det.Transitions, t => Assert.DoesNotContain(t.Trigger, unobs));
        Assert.All(det.Transitions.Where(t => t.Origin != det.InitialState || t.Destination != det.InitialState),
            t => Assert.True(t.Destination.ToString().Count(c => c == '|') <= 1));
    }

    // ------------------------------------------------------------ hand-made examples

    private static (DFA g, HashSet<AbstractEvent> unobs) Example(params Transition[] ts) =>
        (new DFA(ts, ts[0].Origin, "Ex"), new HashSet<AbstractEvent> { U });

    [Fact]
    public void FullyObservableDeterministic_IsDetectableInEverySense()
    {
        State q0 = new("q0"), q1 = new("q1");
        var g = new DFA(new Transition[] { (q0, A, q1), (q1, B, q0) }, q0, "Cycle");
        var none = new HashSet<AbstractEvent>();
        Assert.True(g.IsStronglyDetectable(none));
        Assert.True(g.IsWeaklyDetectable(none));
        Assert.True(g.IsStronglyPeriodicallyDetectable(none));
        Assert.True(g.IsWeaklyPeriodicallyDetectable(none));
    }

    [Fact]
    public void AmbiguityForever_IsNotDetectableInAnySense()
    {
        // q0 -u-> q1, both loop on a: the estimate is {q0,q1} forever.
        State q0 = new("q0"), q1 = new("q1");
        var (g, unobs) = Example((q0, U, q1), (q0, A, q0), (q1, A, q1));
        Assert.False(g.IsStronglyDetectable(unobs));
        Assert.False(g.IsWeaklyDetectable(unobs));
        Assert.False(g.IsStronglyPeriodicallyDetectable(unobs));
        Assert.False(g.IsWeaklyPeriodicallyDetectable(unobs));
    }

    [Fact]
    public void OneDisambiguatingEvent_GivesWeakButNotStrong()
    {
        // a^omega keeps {q0,q1}; any b leads to {q1} forever.
        State q0 = new("q0"), q1 = new("q1");
        var (g, unobs) = Example((q0, U, q1), (q0, A, q0), (q1, A, q1), (q1, B, q1));
        Assert.False(g.IsStronglyDetectable(unobs));
        Assert.True(g.IsWeaklyDetectable(unobs));
        Assert.False(g.IsStronglyPeriodicallyDetectable(unobs));
        Assert.True(g.IsWeaklyPeriodicallyDetectable(unobs));
    }

    [Fact]
    public void AlternatingSingleton_IsPeriodicButNotStrongNorWeak()
    {
        // {q0,q1} -a-> {q2} -b-> {q0,q1} -a-> ...
        State q0 = new("q0"), q1 = new("q1"), q2 = new("q2");
        var (g, unobs) = Example((q0, U, q1), (q0, A, q2), (q1, A, q2), (q2, B, q0));
        Assert.False(g.IsStronglyDetectable(unobs));
        Assert.False(g.IsWeaklyDetectable(unobs));
        Assert.True(g.IsStronglyPeriodicallyDetectable(unobs));
        Assert.True(g.IsWeaklyPeriodicallyDetectable(unobs));
    }

    [Fact]
    public void InitialUncertainty_ResolvedAfterOneEvent_IsStronglyDetectable()
    {
        // Unknown initial state among {q0,q1}; both go to q2 on a, which loops on a.
        State q0 = new("q0"), q1 = new("q1"), q2 = new("q2");
        var g = new DFA(new Transition[] { (q0, A, q2), (q1, A, q2), (q2, A, q2), (q0, B, q1) }, q0, "Merge");
        var none = new HashSet<AbstractEvent>();
        Assert.True(g.IsStronglyDetectable(none, new[] { q0, q1 }));
        Assert.True(g.IsWeaklyDetectable(none, new[] { q0, q1 }));
    }

    [Fact]
    public void BlockingRuns_AreIgnored_OnlyInfiniteObservationsCount()
    {
        // q0 -u-> q1 (dead end), q0 -a-> q0: estimate {q0,q1} forever, but q1 has no infinite future...
        // the observation a^omega still has the ambiguous estimate {q0,q1}, so the system is not strongly detectable;
        // with no unobservable events it is.
        State q0 = new("q0"), q1 = new("q1");
        var (g, unobs) = Example((q0, U, q1), (q0, A, q0));
        Assert.False(g.IsStronglyDetectable(unobs));
        Assert.True(g.IsStronglyDetectable(new HashSet<AbstractEvent>()));

        // No infinite observation at all: strong notions vacuously true, weak ones false.
        var finite = new DFA(new Transition[] { (q0, A, q1) }, q0, "Finite");
        var none = new HashSet<AbstractEvent>();
        Assert.True(finite.IsStronglyDetectable(none));
        Assert.True(finite.IsStronglyPeriodicallyDetectable(none));
        Assert.False(finite.IsWeaklyDetectable(none));
        Assert.False(finite.IsWeaklyPeriodicallyDetectable(none));
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        State q0 = new("q0"), q1 = new("q1"), other = new("zz");
        var g = new DFA(new Transition[] { (q0, A, q1) }, q0, "G");
        var none = new HashSet<AbstractEvent>();
        Assert.Throws<ArgumentNullException>(() => DetectabilityAlgorithms.IsStronglyDetectable(null!, none));
        Assert.Throws<ArgumentNullException>(() => g.IsWeaklyDetectable(null!));
        Assert.Throws<ArgumentNullException>(() => g.IsStronglyDetectable(none, null!));
        Assert.Throws<ArgumentException>(() => g.IsStronglyDetectable(none, Array.Empty<AbstractState>()));
        Assert.Throws<ArgumentException>(() => g.IsWeaklyPeriodicallyDetectable(none, new AbstractState[] { other }));
        Assert.Throws<ArgumentException>(() => g.CreateDetector(none, new AbstractState[] { q0, null! }));
    }
}
