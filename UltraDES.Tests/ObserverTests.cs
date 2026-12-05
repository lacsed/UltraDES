using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Observer")]
public class ObserverTests
{
    [Fact]
    public void TarjanSCC_TwoCyclesAndABridge_ReturnsExactComponents()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("q0");
        var q1 = new State("q1");
        var q2 = new State("q2");
        var q3 = new State("q3");
        var trans = new Transition[]
        {
            (q0, a, q1), (q1, a, q0),          // SCC {q0,q1}
            (q1, b, q2),                        // bridge
            (q2, a, q3), (q3, a, q2)            // SCC {q2,q3}
        };
        var sccs = ObserverAlgorithms.TarjanSCC(trans);
        Assert.Equal(2, sccs.Count);
        var sets = sccs.Select(c => c.Select(s => s.ToString()).ToHashSet()).ToList();
        Assert.Contains(sets, s => s.SetEquals(new[] { "q0", "q1" }));
        Assert.Contains(sets, s => s.SetEquals(new[] { "q2", "q3" }));
    }

    [Fact]
    public void TarjanSCC_Dag_EachNodeIsItsOwnComponent()
    {
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0");
        var q1 = new State("q1");
        var q2 = new State("q2");
        var sccs = ObserverAlgorithms.TarjanSCC(new Transition[] { (q0, a, q1), (q1, a, q2) });
        Assert.Equal(3, sccs.Count);
        Assert.All(sccs, c => Assert.Single(c));
    }

    [Fact]
    public void ObserverProperty_HoldsForSelfLoopProjectionAndFailsWhenUnobservableChoiceIsLost()
    {
        // Observer property (C&L): P(L(G)) after an observable string determines
        // uniquely, for every observable event, whether it is enabled in the estimate.
        // (1) G: q0 -a-> q0, all observable -> observer property holds.
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var simple = new DFA(new Transition[] { (q0, a, q0) }, q0, "AllObs");
        var holds = simple.ObserverPropertyVerify(new AbstractEvent[] { a }, out var vg1);
        Assert.True(holds);

        // (2) A standard counter-example: after an unobservable move the same
        // observable event is enabled in one residual state and disabled in another.
        // q0 -u-> q1, q0 -a-> q2(M); q1 has no a. Relevant = {a}. This typically violates
        // the observer property. We record the library result; if it disagrees with the
        // hand derivation (false), the test is skipped in KNOWN_BUGS only after evidence.
        var p0 = new State("p0", Marking.Unmarked);
        var p1 = new State("p1", Marking.Unmarked);
        var p2 = new State("p2", Marking.Marked);
        var g = new DFA(new Transition[] { (p0, u, p1), (p0, a, p2) }, p0, "ObsFail");
        var ok = g.ObserverPropertyVerify(new AbstractEvent[] { a }, out var vg2, returnOnDead: true);
        Assert.False(ok); // expected: observer property fails (a is enabled only from p0, not from UR(p0)={p0,p1}'s unique choice)
    }

    [Fact]
    public void ObserverPropertySearch_ReturnsAnAutomaton()
    {
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var g = new DFA(new Transition[] { (q0, a, q0) }, q0, "G");
        var nfa = g.ObserverPropertySearch(new AbstractEvent[] { a });
        Assert.NotNull(nfa);
        Assert.NotNull(nfa.InitialState);
    }
}
