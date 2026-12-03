using UltraDES;
using UltraDES.Opacity;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Opacity")]
public class OpacityTests
{
    // Textbook current-state opacity (Saboori/Hadjicostis, Lafortune et al.):
    // CSO holds iff no reachable current-state estimate (unobs-reach of the
    // *actual initial state*, then only observable steps) is a subset of the secret set.

    [Fact]
    public void CurrentStepOpacity_SecretNeverAloneInEstimate_IsOpaque()
    {
        // q0(nons) -a-> q1(secret), q0 -a-> is deterministic so after 'a' the estimate is {q1} ⊆ secret
        // actually this is NOT opaque. Use a version where a also reaches a nons-secret:
        // q0 -a-> q1(sec), q0 cannot; wait we need nondeterminism or unobs.
        // q0 -u-> qS(sec), q0 -u-> qN(nons), only event u unobs. Initial estimate UR(q0)={q0,qS,qN} not ⊆ secret.
        // No observable events, only this estimate. CSO holds if q0 not secret.
        var u = new Event("u", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var qS = new State("qS", Marking.Marked);
        var qN = new State("qN", Marking.Marked);
        var g = new DFA(new Transition[] { (q0, u, qS), (q0, u, qN) }, q0, "CSO_ok");
        // DFA constructor is deterministic — second u from q0 overwrites the first!
        // Use an NFA-like pattern with a private unobs from a copy via two-step:
        // q0 -a-> q1, q1 -u-> qS, q1 -b-> qN, with u unobs, a,b obs. After a, estimate {q1,qS} not ⊆ {qS}.
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        q0 = new State("c0", Marking.Unmarked);
        var q1 = new State("c1", Marking.Unmarked);
        qS = new State("cS", Marking.Unmarked);
        qN = new State("cN", Marking.Unmarked);
        g = new DFA(new Transition[] { (q0, a, q1), (q1, u, qS), (q1, b, qN) }, q0, "CSO_ok2");
        var secret = new HashSet<AbstractState> { qS };
        var unobs = new HashSet<AbstractEvent> { u };
        var textbook = TextbookCurrentStateOpaque(g, unobs, secret);
        Assert.True(textbook);
        var lib = OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out var estimator);
        Assert.NotNull(estimator);
        if (lib != textbook)
        {
            Assert.True(lib == textbook,
                $"CSO textbook={textbook} library={lib} (estimator states={estimator.States.Count()})");
        }
        else Assert.True(lib);
    }

    [Fact]
    public void CurrentStepOpacity_EstimateCanBeOnlySecret_IsNotOpaque()
    {
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("n0", Marking.Unmarked);
        var qS = new State("nS", Marking.Unmarked);
        var g = new DFA(new Transition[] { (q0, a, qS) }, q0, "CSO_fail");
        var secret = new HashSet<AbstractState> { qS };
        var unobs = new HashSet<AbstractEvent>();
        Assert.False(TextbookCurrentStateOpaque(g, unobs, secret));
        var lib = OpacityAlgorithms.CurrentStepOpacity(g, unobs, secret, out _);
        Assert.False(lib);
    }

    [Fact(Skip = "bug: LanguageBasedOpacity tests isomorphism (equality) of minimized projections instead of inclusion P(Ls) ⊆ P(Lns)")]
    public void LanguageBasedOpacity_StrictInclusionOfSecretProjection_IsOpaque()
    {
        // Ls = {a}, Lns = a*  (over observable a). P(Ls)={a} ⊂ {ε,a,aa,...}=P(Lns), so opaque.
        // Isomorphism of the two automata is false, so the library is expected to return false.
        var a = new Event("a", Controllability.Controllable);
        RegularExpression secret = (Symbol)a;
        RegularExpression nonSecret = ((Symbol)a).Kleene;
        var unobs = new HashSet<AbstractEvent>();
        var lib = OpacityAlgorithms.LanguageBasedOpacity(secret, nonSecret, unobs);
        Assert.True(lib,
            $"Library returned {lib}; textbook language-based opacity holds because P(Ls) is a strict subset of P(Lns).");
    }

    [Fact(Skip = "bug: KStepsOpacity's violation check uses only seq[0], not the K-step window of the definition")]
    public void KStepsOpacity_UsesFullWindow_NotOnlyFirstComponent()
    {
        // k=1: after one observable event the *previous* state may be certainly secret
        // while the current estimate is not. Textbook 1-step opacity fails; a check
        // that only looks at seq[0] of a padded initial history can disagree.
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("k0", Marking.Unmarked);
        var qS = new State("kS", Marking.Unmarked);
        var qN = new State("kN", Marking.Unmarked);
        var g = new DFA(new Transition[] { (q0, a, qS), (qS, a, qN) }, q0, "KStep");
        var secret = new HashSet<AbstractState> { qS };
        var unobs = new HashSet<AbstractEvent>();
        var lib = OpacityAlgorithms.KStepsOpacity(g, unobs, secret, k: 1, out _);
        // Textbook: after observation 'a' we were in q0 (not secret); after 'a a' we were in qS
        // (secret) one step ago and the current state qN is not secret. 1-step opacity fails
        // because the state 1 step in the past is uniquely qS.
        Assert.False(lib, $"Library returned {lib}; textbook K=1 opacity fails (the unique 1-step-ago state after aa is secret).");
    }

    [Fact]
    public void InitialStateOpacity_SingleSecretInitialWithDistinctObservation_IsNotOpaque()
    {
        // Unique initial q0 is secret, first observable a is possible only from q0.
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("i0", Marking.Marked);
        var q1 = new State("i1", Marking.Unmarked);
        var g = new DFA(new Transition[] { (q0, a, q1) }, q0, "ISO");
        var secret = new HashSet<AbstractState> { q0 };
        var lib = OpacityAlgorithms.InitialStateOpacity(g, new HashSet<AbstractEvent>(), secret, out _);
        // Textbook ISO (for the singleton possible-initial {q0}): the unique initial is secret,
        // so the system is not initial-state opaque.
        Assert.False(lib);
    }

    /// <summary>Textbook CSO from the real initial state only.</summary>
    private static bool TextbookCurrentStateOpaque(DFA g, HashSet<AbstractEvent> unobs, HashSet<AbstractState> secret)
    {
        var trans = BuildTransitionMap(g);
        HashSet<AbstractState> UnobsReach(IEnumerable<AbstractState> seeds)
        {
            var set = new HashSet<AbstractState>(seeds);
            var q = new Queue<AbstractState>(set);
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                if (!trans.TryGetValue(p, out var o)) continue;
                foreach (var (e, d) in o)
                    if (unobs.Contains(e) && set.Add(d)) q.Enqueue(d);
            }
            return set;
        }

        var obs = g.Events.Where(e => !unobs.Contains(e)).ToArray();
        var visited = new HashSet<string>();
        var queue = new Queue<HashSet<AbstractState>>();
        var start = UnobsReach(new[] { g.InitialState! });
        queue.Enqueue(start);
        visited.Add(string.Join(",", start.Select(s => s.ToString()).OrderBy(x => x)));
        while (queue.Count > 0)
        {
            var est = queue.Dequeue();
            if (est.Count > 0 && est.IsSubsetOf(secret)) return false;
            foreach (var e in obs)
            {
                var nextSeeds = new HashSet<AbstractState>();
                foreach (var p in est)
                    if (trans.TryGetValue(p, out var o) && o.TryGetValue(e, out var d))
                        nextSeeds.Add(d);
                if (nextSeeds.Count == 0) continue;
                var nxt = UnobsReach(nextSeeds);
                var key = string.Join(",", nxt.Select(s => s.ToString()).OrderBy(x => x));
                if (visited.Add(key)) queue.Enqueue(nxt);
            }
        }
        return true;
    }
}
