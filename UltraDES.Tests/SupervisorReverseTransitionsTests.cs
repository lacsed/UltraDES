using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Regression tests for the supervisor fixpoint (see KNOWN_BUGS.md, "Fixed"): <c>RemoveBlockingStates</c> released the
/// cached reverse transitions, and when the loop of <c>FindSupervisor</c> ran a second time the reachability pass called
/// <c>RemoveBadStates</c> on states made unreachable by the first pass, dereferencing the released cache
/// (<see cref="System.NullReferenceException"/>). It needs a blocking state whose removal creates a bad state (through
/// an uncontrollable event) and a state reachable only through that bad state.
/// </summary>
[Trait("Area", "SupervisorFixpoint")]
public class SupervisorReverseTransitionsTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event C = new("c", Controllability.Controllable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);

    private static State S(string n, bool m) => new(n, m ? Marking.Marked : Marking.Unmarked);

    // s0 (marked) -a-> s1; s1 -u-> s2 (dead, unmarked); s1 -b-> s3 (marked) -c-> s0.
    // s2 is blocking, so s1 is bad (u is uncontrollable), so a is disabled and s3 becomes unreachable.
    private static DFA Plant(string suffix = "")
    {
        State s0 = S("s0" + suffix, true), s1 = S("s1" + suffix, false), s2 = S("s2" + suffix, false), s3 = S("s3" + suffix, true);
        return new DFA(new Transition[] { (s0, A, s1), (s1, U, s2), (s1, B, s3), (s3, C, s0) }, s0, "G" + suffix);
    }

    private static DFA AllowAll()
    {
        var q = S("e", true);
        return new DFA(new Transition[] { (q, A, q), (q, B, q), (q, C, q), (q, U, q) }, q, "E");
    }

    [Fact]
    public void MonolithicSupervisor_SecondFixpointPassWithUnreachableStates_DoesNotThrow()
    {
        var sup = DFA.MonolithicSupervisor(new[] { Plant() }, new[] { AllowAll() }, true);

        Assert.Equal(1, sup.Size);
        Assert.Empty(sup.Transitions);
        Assert.True(sup.InitialState.IsMarked);
    }

    [Fact]
    public void MonolithicSupervisor_SecondFixpointPass_WithTwoPlants_MatchesExpectedLanguage()
    {
        // A second, independent plant keeps the supervisor nonempty: only its loop survives.
        State t0 = S("t0", true), t1 = S("t1", false);
        var d = new Event("d", Controllability.Controllable);
        var e = new Event("e", Controllability.Uncontrollable);
        var other = new DFA(new Transition[] { (t0, d, t1), (t1, e, t0) }, t0, "H");

        var sup = DFA.MonolithicSupervisor(new[] { Plant(), other }, new[] { AllowAll() }, true);

        Assert.Equal(2, sup.Size);
        Assert.Equal(new[] { "d", "e" }, sup.Transitions.Select(t => t.Trigger.ToString()).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void CompositionalModularSupervisor_SecondFixpointPass_MatchesMonolithic()
    {
        var mono = DFA.MonolithicSupervisor(new[] { Plant() }, new[] { AllowAll() }, true);
        var modular = DFA.CompositionalModularSupervisor(new[] { Plant() }, new[] { AllowAll() }).ToList();

        Assert.Single(modular);
        Assert.Equal(mono.Size, modular[0].Size);
    }
}
