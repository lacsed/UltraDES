using UltraDES;
using UltraDES.Opacity;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Opacity notions checked against direct (brute-force) textbook definitions. Library convention kept:
/// the possible initial states X0 are all states of the automaton.
/// </summary>
[Trait("Area", "OpacityFixes")]
public class OpacityFixTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);
    private static readonly Event V = new("v", Controllability.Uncontrollable);

    // ------------------------------------------------------------ references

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

    private static string Key<T>(IEnumerable<T> items) => string.Join(";", items.Select(i => i!.ToString()).OrderBy(s => s, StringComparer.Ordinal));

    private static bool RefCurrentState(DFA g, HashSet<AbstractEvent> unobs, HashSet<AbstractState> secret, IEnumerable<AbstractState>? x0 = null)
    {
        var map = BuildTransitionMap(g);
        var obs = g.Events.Where(e => !unobs.Contains(e)).ToArray();
        var start = UR(map, unobs, x0 ?? new[] { g.InitialState! });
        var seen = new HashSet<string> { Key(start) };
        var queue = new Queue<HashSet<AbstractState>>(new[] { start });
        while (queue.Count > 0)
        {
            var x = queue.Dequeue();
            if (x.Count > 0 && x.IsSubsetOf(secret)) return false;
            foreach (var e in obs)
            {
                var n = Step(map, unobs, x, e);
                if (n.Count > 0 && seen.Add(Key(n))) queue.Enqueue(n);
            }
        }
        return true;
    }

    /// <summary>Pair estimates (initial, current); violated(M) decides non-opacity.</summary>
    private static bool RefPairs(DFA g, HashSet<AbstractEvent> unobs,
        Func<HashSet<(AbstractState x0, AbstractState x)>, bool> violated, IEnumerable<AbstractState>? initial = null)
    {
        var map = BuildTransitionMap(g);
        var obs = g.Events.Where(e => !unobs.Contains(e)).ToArray();
        var start = new HashSet<(AbstractState, AbstractState)>(
            (initial ?? new[] { g.InitialState! }).Distinct().SelectMany(x0 => UR(map, unobs, new[] { x0 }).Select(x => (x0, x))));
        var seen = new HashSet<string> { Key(start) };
        var queue = new Queue<HashSet<(AbstractState, AbstractState)>>(new[] { start });
        while (queue.Count > 0)
        {
            var m = queue.Dequeue();
            if (m.Count > 0 && violated(m)) return false;
            foreach (var e in obs)
            {
                var n = new HashSet<(AbstractState, AbstractState)>(
                    m.SelectMany(p => Step(map, unobs, new[] { p.Item2 }, e).Select(y => (p.Item1, y))));
                if (n.Count > 0 && seen.Add(Key(n))) queue.Enqueue(n);
            }
        }
        return true;
    }

    /// <summary>
    /// K-step opacity by enumerating every observation of length ≤ maxLen and computing the delayed
    /// estimates X(j | ω) = F_j ∩ C_j (forward estimate ∩ states that can produce the rest of ω).
    /// </summary>
    private static bool RefKStep(DFA g, HashSet<AbstractEvent> unobs, HashSet<AbstractState> secret, int k, int maxLen, IEnumerable<AbstractState>? x0 = null)
    {
        var map = BuildTransitionMap(g);
        var obs = g.Events.Where(e => !unobs.Contains(e)).ToArray();
        var all = g.States.ToArray();

        bool Check(List<AbstractEvent> w, List<HashSet<AbstractState>> f)
        {
            var n = w.Count;
            var c = new HashSet<AbstractState>[n + 1];
            c[n] = new HashSet<AbstractState>(all);
            for (var j = n - 1; j >= 0; j--)
                c[j] = new HashSet<AbstractState>(all.Where(x => Step(map, unobs, new[] { x }, w[j]).Overlaps(c[j + 1]) ||
                    UR(map, unobs, new[] { x }).Any(y => map.TryGetValue(y, out var o) && o.TryGetValue(w[j], out var d) && c[j + 1].Contains(d))));
            for (var j = Math.Max(0, n - k); j <= n; j++)
            {
                var x = new HashSet<AbstractState>(f[j].Where(c[j].Contains));
                if (x.Count > 0 && x.IsSubsetOf(secret)) return false;
            }
            return true;
        }

        bool Dfs(List<AbstractEvent> w, List<HashSet<AbstractState>> f)
        {
            if (!Check(w, f)) return false;
            if (w.Count == maxLen) return true;
            foreach (var e in obs)
            {
                var n = Step(map, unobs, f[^1], e);
                if (n.Count == 0) continue;
                w.Add(e); f.Add(n);
                var ok = Dfs(w, f);
                w.RemoveAt(w.Count - 1); f.RemoveAt(f.Count - 1);
                if (!ok) return false;
            }
            return true;
        }

        return Dfs(new List<AbstractEvent>(), new List<HashSet<AbstractState>> { UR(map, unobs, x0 ?? new[] { g.InitialState! }) });
    }

    private static (DFA g, HashSet<AbstractEvent> unobs, HashSet<AbstractState> secret) RandomCase(int seed)
    {
        var rng = new Random(seed);
        var g = BuildRandomDfa(rng, new AbstractEvent[] { A, B, U, V }, $"R{seed}", 2, 5, 0.45, 0.3);
        var unobs = new HashSet<AbstractEvent>();
        if (rng.NextDouble() < 0.8) unobs.Add(U);
        if (rng.NextDouble() < 0.4) unobs.Add(V);
        var secret = new HashSet<AbstractState>(g.States.Where(_ => rng.NextDouble() < 0.4));
        return (g, unobs, secret);
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 60).Select(i => new object[] { 20261203 + i });

    // ------------------------------------------------------------ random cross-checks

    private static HashSet<AbstractState> RandomX0(DFA g, int seed)
    {
        var rng = new Random(seed * 13 + 5);
        var x0 = new HashSet<AbstractState>(g.States.Where(_ => rng.NextDouble() < 0.5));
        if (x0.Count == 0) x0.Add(g.States.ElementAt(rng.Next(g.States.Count())));
        return x0;
    }

    private static HashSet<(AbstractState, AbstractState)> RandomPairs(DFA g, int seed)
    {
        var rng = new Random(seed * 7 + 1);
        return new HashSet<(AbstractState, AbstractState)>(
            g.States.SelectMany(x => g.States.Select(y => (x, y))).Where(_ => rng.NextDouble() < 0.5));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void DefaultOverloads_StartFromTheAutomatonInitialState(int seed)
    {
        var (g, unobs, secret) = RandomCase(seed);
        Assert.Equal(RefCurrentState(g, unobs, secret), OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out var est));
        Assert.NotNull(est);
        Assert.Equal(RefPairs(g, unobs, m => m.All(p => secret.Contains(p.x0))),
                     OpacityAlgorithms.InitialStateOpacity(g, unobs, secret, out _));
        var pairs = RandomPairs(g, seed);
        Assert.Equal(RefPairs(g, unobs, m => m.All(pairs.Contains)),
                     OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, out _));
        foreach (var k in new[] { 1, 2 })
            Assert.Equal(RefKStep(g, unobs, secret, k, maxLen: 7), OpacityAlgorithms.KStepsOpacity(g, unobs, secret, k, out _));
        // the default equals the explicit overload with X0 = {initial state}
        var init = new[] { g.InitialState! };
        Assert.Equal(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _), OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, init, out _));
        Assert.Equal(OpacityAlgorithms.InitialStateOpacity(g, unobs, secret, out _), OpacityAlgorithms.InitialStateOpacity(g, unobs, secret, init, out _));
        Assert.Equal(OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, out _), OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, init, out _));
        Assert.Equal(OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 2, out _), OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 2, init, out _));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void ExplicitInitialStates_MatchReference_AndAllStatesReproducesTheOldConvention(int seed)
    {
        var (g, unobs, secret) = RandomCase(seed);
        var pairs = RandomPairs(g, seed);
        var x0Sets = new[] { RandomX0(g, seed), new HashSet<AbstractState>(g.States) };   // random subset, and X0 = Q (old behaviour)
        foreach (var x0 in x0Sets)
        {
            Assert.Equal(RefCurrentState(g, unobs, secret, x0), OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, x0, out var est));
            Assert.NotNull(est);
            Assert.Equal(RefPairs(g, unobs, m => m.All(p => secret.Contains(p.x0)), x0),
                         OpacityAlgorithms.InitialStateOpacity(g, unobs, secret, x0, out _));
            Assert.Equal(RefPairs(g, unobs, m => m.All(pairs.Contains), x0),
                         OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, x0, out _));
            foreach (var k in new[] { 1, 2 })
                Assert.Equal(RefKStep(g, unobs, secret, k, 7, x0), OpacityAlgorithms.KStepsOpacity(g, unobs, secret, k, x0, out _));
            Assert.Equal(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, x0, out _),
                         OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 0, x0, out _));
        }
    }

    // ------------------------------------------------------------ hand-made cases

    [Fact]
    public void CurrentStep_StateReachedByUnobservableAfterObservation_IsInTheEstimate()
    {
        // q0 -a-> q1 -u-> q2: after "a" the estimate is {q1, q2}; with secret {q1} the system is opaque.
        // (The old BFS never added q2 and reported a violation.)
        var q0 = new State("q0"); var q1 = new State("q1"); var q2 = new State("q2"); var q3 = new State("q3");
        var g = new DFA(new Transition[] { (q0, A, q1), (q1, U, q2), (q2, B, q3) }, q0, "G");
        var unobs = new HashSet<AbstractEvent> { U };
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(g, unobs, new HashSet<AbstractState> { q1 }, out _));
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, unobs, new HashSet<AbstractState> { q3 }, out _));
    }

    [Fact]
    public void CurrentStep_ObservableEventIsNotAppliedTwice()
    {
        // q0 -a-> q1 -u-> q2 -a-> q3 (secret). After ONE "a" the estimate is {q1,q2} (+ q3 from q2): never {q3} alone
        // after one a from q0; "a" gives {q1,q2}, "aa" gives {q3}: not opaque (X0 = {q0}).
        var q0 = new State("q0"); var q1 = new State("q1"); var q2 = new State("q2"); var q3 = new State("q3");
        var g = new DFA(new Transition[] { (q0, A, q1), (q1, U, q2), (q2, A, q3) }, q0, "G");
        var unobs = new HashSet<AbstractEvent> { U };
        var secret = new HashSet<AbstractState> { q3 };
        Assert.Equal(RefCurrentState(g, unobs, secret), OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _));
        var secret2 = new HashSet<AbstractState> { q1, q2 };
        Assert.Equal(RefCurrentState(g, unobs, secret2), OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret2, out _));
        // default X0 = {q0}: "a" gives {q1,q2}, "aa" gives {q3} (secret): not opaque; secret {q1,q2}: {q1,q2} ⊆ secret2: not opaque
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _));
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret2, out _));
        // X0 = Q (old convention) agrees with the reference too
        Assert.Equal(RefCurrentState(g, unobs, secret, g.States), OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, g.States, out _));
    }

    [Fact]
    public void KSteps_PastStateCertainlySecret_IsNotOpaque_ButCurrentStepIs()
    {
        // q0 -a-> s -b-> n, q0 -a-> m -b-> n, s -c..: after "a" the estimate is {s, m} (CSO holds for secret {s}),
        // after "a b" it is still impossible to know: X(1 | ab) = {s, m}. Make m unable to do b: then X(1|ab) = {s}.
        var c = new Event("c", Controllability.Controllable);
        var q0 = new State("q0"); var s = new State("s"); var m = new State("m"); var n = new State("n"); var p = new State("p");
        var g = new DFA(new Transition[] { (q0, A, s), (p, A, m), (s, B, n), (m, c, n) }, q0, "G");
        var unobs = new HashSet<AbstractEvent>();
        var secret = new HashSet<AbstractState> { s };
        // p is only a possible initial state: use X0 = {q0, p} (or Q); with the default X0 = {q0} the secret s is certain at once.
        var x0 = new[] { q0, p };
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, x0, out _));
        Assert.False(OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 1, x0, out _));
        Assert.False(RefKStep(g, unobs, secret, 1, 4, x0));
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, g.States, out _));
        Assert.False(OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 1, g.States, out _));
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _));   // default X0 = {q0}: "a" => {s}
    }

    [Fact]
    public void KSteps_SecretKnownOnlyAfterTwoMoreObservations_DependsOnK()
    {
        // X0 = {q0, p}. s -b-> n1 -c-> n2 and m -b-> o1 (m, o1 cannot do c), s and m also reachable by a from q0/p.
        // After "b" the estimate {n1, o1} hides whether we came from s; only after "b c" is "we were in s" certain,
        // and that is 2 observations after leaving s ("b c" from s): 2-step opacity fails, 1-step and current-state hold.
        var c = new Event("c", Controllability.Controllable);
        var q0 = new State("q0"); var p = new State("p"); var s = new State("s"); var m = new State("m");
        var n1 = new State("n1"); var n2 = new State("n2"); var o1 = new State("o1");
        var g = new DFA(new Transition[] { (q0, A, s), (p, A, m), (s, B, n1), (n1, c, n2), (m, B, o1) }, q0, "G");
        var unobs = new HashSet<AbstractEvent>();
        var secret = new HashSet<AbstractState> { s };
        var x0 = new[] { q0, p };      // p is a second possible initial state (the plant may also start where "a" leads to m)
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, x0, out _));
        foreach (var k in new[] { 1, 2, 3 })
        {
            Assert.Equal(RefKStep(g, unobs, secret, k, 6, x0), OpacityAlgorithms.KStepsOpacity(g, unobs, secret, k, x0, out _));
            Assert.Equal(RefKStep(g, unobs, secret, k, 6, g.States), OpacityAlgorithms.KStepsOpacity(g, unobs, secret, k, g.States, out _));
        }
        Assert.True(OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 1, x0, out _));
        Assert.False(OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 2, x0, out _));
        // default X0 = {q0}: the run is a b c and nothing hides s, so already the current state is secret after "a"
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _));
    }

    [Fact]
    public void KSteps_NegativeK_Throws_AndZeroIsCurrentStep()
    {
        var (g, unobs, secret) = RandomCase(7);
        Assert.Throws<ArgumentOutOfRangeException>(() => OpacityAlgorithms.KStepsOpacity(g, unobs, secret, -1, out _));
        Assert.Equal(OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _),
                     OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 0, out _));
    }

    [Fact]
    public void InitialFinal_OneSecretPairInAnEstimateWithANonSecretPair_IsOpaque()
    {
        // Every estimate contains a non-secret pair => opaque (the old check returned false as soon as ANY pair was secret).
        var q0 = new State("q0"); var q1 = new State("q1");
        var g = new DFA(new Transition[] { (q0, A, q1), (q1, A, q0) }, q0, "G");
        var unobs = new HashSet<AbstractEvent>();
        var pairs = new HashSet<(AbstractState, AbstractState)> { (q0, q0) };
        // X0 = Q: the estimate {(q0,q0),(q1,q1)} has a non-secret pair, then {(q0,q1),(q1,q0)}, ...: opaque
        Assert.True(OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, g.States, out _));
        var all = new HashSet<(AbstractState, AbstractState)> { (q0, q0), (q1, q1), (q0, q1), (q1, q0) };
        Assert.False(OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, all, g.States, out _));
        // default X0 = {q0}: the initial estimate is {(q0,q0)} = the secret pairs: not opaque; a secret pair never reached: opaque
        Assert.False(OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, out _));
        Assert.True(OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, new HashSet<(AbstractState, AbstractState)> { (q1, q1) }, out _));
    }

    [Fact]
    public void LanguageBased_InclusionNotEquality()
    {
        var none = new HashSet<AbstractEvent>();
        RegularExpression a = (Symbol)A, b = (Symbol)B, u = (Symbol)U;
        Assert.True(OpacityAlgorithms.LanguageBasedOpacity(a, a.Kleene, none));          // {a} ⊂ a*
        Assert.True(OpacityAlgorithms.LanguageBasedOpacity(a * b, a * b + b, none));      // equal part + extra
        Assert.True(OpacityAlgorithms.LanguageBasedOpacity(a * b, a * b, none));          // equal
        Assert.False(OpacityAlgorithms.LanguageBasedOpacity(a.Kleene, a, none));          // a* ⊄ {a}
        Assert.False(OpacityAlgorithms.LanguageBasedOpacity(a * b, a, none));             // ab ∉ {a}
        Assert.False(OpacityAlgorithms.LanguageBasedOpacity(a + b, b, none));
        // with u unobservable: P(a u b) = ab = P(u a b)
        var unobs = new HashSet<AbstractEvent> { U };
        Assert.True(OpacityAlgorithms.LanguageBasedOpacity(a * u * b, u * a * b + a, unobs));
        Assert.False(OpacityAlgorithms.LanguageBasedOpacity(a * u * b, u * a, unobs));
    }

    [Fact]
    public void InitialState_DefaultX0IsTheInitialState_ExplicitSetGivesTheLiteratureDefinition()
    {
        // Saboori-Hadjicostis: X0 is a SET of possible initial states, S ⊆ X0 secret.
        // q0 -a-> q2, q1 -a-> q2 (q0, q1 indistinguishable by "a"); q1 -b-> q3 (only q1 can do b).
        var q0 = new State("q0"); var q1 = new State("q1"); var q2 = new State("q2"); var q3 = new State("q3");
        var g = new DFA(new Transition[] { (q0, A, q2), (q1, A, q2), (q1, B, q3) }, q0, "G");
        var unobs = new HashSet<AbstractEvent>();
        var s0 = new HashSet<AbstractState> { q0 };
        // Default X0 = {q0}: the only possible initial state is secret => never opaque; secret elsewhere => opaque.
        Assert.False(OpacityAlgorithms.InitialStateOpacity(g, unobs, s0, out _));
        Assert.True(OpacityAlgorithms.InitialStateOpacity(g, unobs, new HashSet<AbstractState> { q1 }, out _));
        // X0 = {q0, q1}, secret q0: "a" can also come from q1 (non secret) and nothing else starts from q0 => opaque
        Assert.True(OpacityAlgorithms.InitialStateOpacity(g, unobs, s0, new[] { q0, q1 }, out _));
        // secret q1: "b" can only come from q1 => not opaque
        Assert.False(OpacityAlgorithms.InitialStateOpacity(g, unobs, new HashSet<AbstractState> { q1 }, new[] { q0, q1 }, out _));
        // duplicates in X0 are ignored
        Assert.True(OpacityAlgorithms.InitialStateOpacity(g, unobs, s0, new[] { q0, q1, q1, q0 }, out _));
        // secret states outside X0 are irrelevant
        Assert.True(OpacityAlgorithms.InitialStateOpacity(g, unobs, new HashSet<AbstractState> { q3 }, new[] { q0, q1 }, out _));
    }

    [Fact]
    public void InvalidInitialStates_AreRejectedWithClearErrors()
    {
        var (g, unobs, secret) = RandomCase(11);
        var foreign = new State("foreign");
        var pairs = new HashSet<(AbstractState, AbstractState)>();
        Assert.Throws<ArgumentException>(() => OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, Array.Empty<AbstractState>(), out _));
        Assert.Throws<ArgumentNullException>(() => OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, (IEnumerable<AbstractState>)null!, out _));
        Assert.Throws<ArgumentException>(() => OpacityAlgorithms.InitialStateOpacity(g, unobs, secret, new[] { foreign }, out _));
        Assert.Throws<ArgumentException>(() => OpacityAlgorithms.InitialFinalStateOpacity(g, unobs, pairs, new[] { foreign }, out _));
        Assert.Throws<ArgumentException>(() => OpacityAlgorithms.KStepsOpacity(g, unobs, secret, 1, new[] { foreign }, out _));
        // k is validated first
        Assert.Throws<ArgumentOutOfRangeException>(() => OpacityAlgorithms.KStepsOpacity(g, unobs, secret, -1, new[] { foreign }, out _));
        // an automaton without initial state cannot use the default overloads
        var a = new State("a0", Marking.Unmarked);
        var empty = new DFA(new Transition[] { (a, A, a) }, a, "NoMarked").CoaccessiblePart;
        Assert.Null(empty.InitialState);
        Assert.Throws<ArgumentException>(() => OpacityAlgorithms.CurrentStepOpacity(empty, unobs, secret, out _));
        Assert.Throws<ArgumentException>(() => OpacityAlgorithms.InitialStateOpacity(empty, unobs, secret, out _));
    }
}
