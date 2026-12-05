using UltraDES;
using UltraDES.Diagnosability;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Diagnosability with the library's convention: the plant G is composed with the labeler N -f-> Y -f-> Y and the
/// observer of K = Labeler || G is passed to IsDiagnosable. Reference: Sampath et al. definition checked with a
/// twin-plant search that counts post-fault moves of the faulty copy up to |K|^2 + 1 (pigeonhole => cycle).
/// </summary>
[Trait("Area", "DiagnosabilityFixes")]
public class DiagnosabilityFixTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event C = new("c", Controllability.Controllable);
    private static readonly Event F = new("f", Controllability.Uncontrollable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);

    internal static DFA Labeled(DFA g, AbstractEvent fault)
    {
        var n = new State("N", Marking.Marked);
        var y = new State("Y", Marking.Marked);
        var labeler = new DFA(new Transition[] { (n, fault, y), (y, fault, y) }, n, "Labeler");
        return labeler.ParallelCompositionWith(g);
    }

    private static bool Faulty(AbstractState x) => x.ToString().Split('|').Any(t => t.Trim() == "Y");

    private static bool ReferenceDiagnosable(DFA k, HashSet<AbstractEvent> unobs)
    {
        var map = BuildTransitionMap(k);
        var n = k.States.Count();
        var bound = n * n + 1;
        var start = (k.InitialState!, k.InitialState!, 0);
        var seen = new HashSet<(AbstractState, AbstractState, int)> { start };
        var queue = new Queue<(AbstractState x1, AbstractState x2, int c)>(new[] { start });
        IEnumerable<(AbstractEvent e, AbstractState d)> Out(AbstractState x) =>
            map.TryGetValue(x, out var o) ? o.Select(p => (p.Key, p.Value)) : Enumerable.Empty<(AbstractEvent, AbstractState)>();

        while (queue.Count > 0)
        {
            var (x1, x2, c) = queue.Dequeue();
            if (c >= bound) return false;
            var next = new List<(AbstractState, AbstractState, bool)>();
            foreach (var (e, d1) in Out(x1))
            {
                if (unobs.Contains(e)) next.Add((d1, x2, true));
                else if (map.TryGetValue(x2, out var o2) && o2.TryGetValue(e, out var d2)) next.Add((d1, d2, true));
            }
            foreach (var (e, d2) in Out(x2))
                if (unobs.Contains(e)) next.Add((x1, d2, false));
            foreach (var (y1, y2, moved) in next)
            {
                var confused = Faulty(y1) && !Faulty(y2);
                var nc = confused ? c + (moved ? 1 : 0) : 0;
                var st = (y1, y2, Math.Min(nc, bound));
                if (seen.Add(st)) queue.Enqueue(st);
            }
        }
        return true;
    }

    private static bool Lib(DFA g, params AbstractEvent[] unobs)
    {
        var k = Labeled(g, F);
        var set = new HashSet<AbstractEvent>(unobs);
        return DiagnosticsAlgoritms.IsDiagnosable(DiagnosticsAlgoritms.CreateObserver(k, set));
    }

    [Fact]
    public void AmbiguousCycleAfterFault_IsNotDiagnosable()
    {
        var n0 = new State("n0"); var f0 = new State("f0");
        var g = new DFA(new Transition[] { (n0, A, n0), (n0, F, f0), (f0, A, f0) }, n0, "G");
        Assert.False(Lib(g, F));
        Assert.False(ReferenceDiagnosable(Labeled(g, F), new HashSet<AbstractEvent> { F }));
    }

    [Fact]
    public void CertainlyFaultyLoop_IsDiagnosable()
    {
        // The certainly-faulty b-loop made the old name check ("Y" in a cycle) answer false.
        var n0 = new State("n0"); var f0 = new State("f0"); var f1 = new State("f1");
        var g = new DFA(new Transition[] { (n0, A, n0), (n0, F, f0), (f0, B, f1), (f1, B, f1) }, n0, "G");
        Assert.True(Lib(g, F));
    }

    [Fact]
    public void LibraryExampleProgram_IsDiagnosable()
    {
        // "Opacity and Diagnosability/Program.cs": normal b a c*, faulty (f) a b c*: the first observation tells.
        var q1 = new State("q1"); var q2 = new State("q2"); var q3 = new State("q3"); var q4 = new State("q4"); var q5 = new State("q5");
        var f = new Event("f", Controllability.Controllable);
        var g = new DFA(new Transition[] { (q1, f, q3), (q1, B, q2), (q2, A, q5), (q5, C, q5), (q4, B, q5), (q3, A, q4) }, q1, "G");
        var k = Labeled(g, f);
        var unobs = new HashSet<AbstractEvent> { f };
        Assert.True(ReferenceDiagnosable(k, unobs));
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(DiagnosticsAlgoritms.CreateObserver(k, unobs)));
    }

    [Fact]
    public void UncertainCycleThatIsNotIndeterminate_IsDiagnosable()
    {
        // 0 -a-> 2 -a-> 0 (normal), 0 -f-> 1 -a-> 3 -b-> 3. The observer cycles through the uncertain estimates
        // {0N,1Y} -a-> {2N,3Y} -a-> {0N,1Y}, but no faulty trace can follow that cycle: after f a, only b is possible
        // and b reveals the fault. Exact (verifier) answer: diagnosable.
        var s0 = new State("s0"); var s1 = new State("s1"); var s2 = new State("s2"); var s3 = new State("s3");
        var g = new DFA(new Transition[] { (s0, A, s2), (s2, A, s0), (s0, F, s1), (s1, A, s3), (s3, B, s3) }, s0, "G");
        Assert.True(ReferenceDiagnosable(Labeled(g, F), new HashSet<AbstractEvent> { F }));
        Assert.True(Lib(g, F));
    }

    [Fact]
    public void FaultFollowedByUnobservableEvents_IsHandled()
    {
        // n0 -a-> n0, n0 -f-> f0 -u-> f1 -a-> f1, u unobservable too: after f the faulty copy follows a* like the
        // normal one: not diagnosable. Variant where f1 does b instead: diagnosable.
        var n0 = new State("n0"); var f0 = new State("f0"); var f1 = new State("f1");
        var g = new DFA(new Transition[] { (n0, A, n0), (n0, F, f0), (f0, U, f1), (f1, A, f1) }, n0, "G");
        Assert.False(Lib(g, F, U));
        var g2 = new DFA(new Transition[] { (n0, A, n0), (n0, F, f0), (f0, U, f1), (f1, B, f1) }, n0, "G2");
        Assert.True(Lib(g2, F, U));
    }

    [Fact]
    public void ObserverWithoutObservableMoves_IsASingleEstimate()
    {
        // Only unobservable events: the observer is the single estimate UR(n0) with no transition.
        var n0 = new State("n0"); var f0 = new State("f0");
        var g = new DFA(new Transition[] { (n0, F, f0) }, n0, "G");
        var k = Labeled(g, F);
        var obs = DiagnosticsAlgoritms.CreateObserver(k, new HashSet<AbstractEvent> { F });
        Assert.Single(obs.States);
        Assert.Empty(obs.Transitions);
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(obs));
    }

    [Fact]
    public void Observer_MatchesSubsetConstructionOnRandomPlants()
    {
        // The observer (old implementation threw "Automaton is not deterministic" on some plants) must accept
        // exactly the projected language: every observable word is defined in the observer iff some plant path
        // with that projection exists.
        for (var seed = 0; seed < 40; seed++)
        {
            var rng = new Random(9000 + seed);
            var g = BuildRandomDfa(rng, new AbstractEvent[] { A, B, F, U }, $"O{seed}", 2, 5, 0.45, 0.3);
            var unobs = new HashSet<AbstractEvent> { F, U };
            var obs = DiagnosticsAlgoritms.CreateObserver(g, unobs);
            var map = BuildTransitionMap(g);
            HashSet<AbstractState> Ur(IEnumerable<AbstractState> seeds)
            {
                var set = new HashSet<AbstractState>(seeds); var st = new Stack<AbstractState>(set);
                while (st.Count > 0)
                {
                    var x = st.Pop();
                    if (map.TryGetValue(x, out var o)) foreach (var (e, d) in o) if (unobs.Contains(e) && set.Add(d)) st.Push(d);
                }
                return set;
            }
            foreach (var word in EnumerateWords(new AbstractEvent[] { A, B }, 4))
            {
                var est = Ur(new[] { g.InitialState! });
                foreach (var e in word)
                    est = Ur(est.Where(x => map.TryGetValue(x, out var o) && o.ContainsKey(e)).Select(x => map[x][e]).ToList());
                var defined = word.Length == 0 || est.Count > 0;
                var (libDefined, _) = RunWord(obs, word);
                Assert.True(defined == libDefined, $"seed {seed} word {WordKey(word)}: expected defined={defined}");
            }
        }
    }

    [Fact]
    public void NoFaultLabel_IsDiagnosable()
    {
        var n0 = new State("n0"); var n1 = new State("n1");
        var g = new DFA(new Transition[] { (n0, A, n1), (n1, U, n0) }, n0, "G");
        var obs = DiagnosticsAlgoritms.CreateObserver(g, new HashSet<AbstractEvent> { U });
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(obs));
    }

    [Fact]
    public void ObserverNotBuiltByCreateObserver_UsesUncertainCycleFallback()
    {
        // AccessiblePart returns a new automaton, so IsDiagnosable cannot see the plant: it uses the diagnoser
        // condition (a cycle of uncertain estimates), which is only necessary for non-diagnosability.
        var n0 = new State("n0"); var n1 = new State("n1"); var f0 = new State("f0"); var f1 = new State("f1");
        var bad = new DFA(new Transition[] { (n0, A, n0), (n0, F, f0), (f0, A, f0) }, n0, "Bad");
        var good = new DFA(new Transition[] { (n0, A, n1), (n1, A, n1), (n0, F, f0), (f0, B, f1), (f1, B, f1) }, n0, "Good");
        // diagnosable, but {N|n0, Y|f0} -a-> itself is an uncertain self-loop: the fallback is conservative here
        var conservative = new DFA(new Transition[] { (n0, A, n0), (n0, F, f0), (f0, B, f1), (f1, B, f1) }, n0, "Cons");
        var unobs = new HashSet<AbstractEvent> { F };
        Assert.False(DiagnosticsAlgoritms.IsDiagnosable(DiagnosticsAlgoritms.CreateObserver(Labeled(bad, F), unobs).AccessiblePart));
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(DiagnosticsAlgoritms.CreateObserver(Labeled(good, F), unobs).AccessiblePart));
        Assert.False(DiagnosticsAlgoritms.IsDiagnosable(DiagnosticsAlgoritms.CreateObserver(Labeled(conservative, F), unobs).AccessiblePart));
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(DiagnosticsAlgoritms.CreateObserver(Labeled(conservative, F), unobs)));
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 80).Select(i => new object[] { 20261300 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomPlants_MatchVerifierReference(int seed)
    {
        var rng = new Random(seed);
        var g = BuildRandomDfa(rng, new AbstractEvent[] { A, B, F, U }, $"G{seed}", 2, 5, 0.45, 0.3);
        var unobs = new HashSet<AbstractEvent> { F };
        if (rng.NextDouble() < 0.5) unobs.Add(U);
        if (!g.Events.Contains(F)) return; // no fault: trivially diagnosable, nothing interesting to compare
        var k = Labeled(g, F);
        var expected = ReferenceDiagnosable(k, unobs);
        var observer = DiagnosticsAlgoritms.CreateObserver(k, unobs);
        Assert.Equal(expected, DiagnosticsAlgoritms.IsDiagnosable(observer));
    }
}
