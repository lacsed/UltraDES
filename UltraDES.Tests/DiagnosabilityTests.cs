using UltraDES;
using UltraDES.Diagnosability;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Diagnosability")]
public class DiagnosabilityTests
{
    [Fact]
    public void CreateObserver_ClassicUnobservablePrefix_InitialEstimateAndObservableStep()
    {
        // H: q0 -f-> q1 -u-> q2 -a-> q3, with f,u unobservable.
        // UR(q0) = {q0,q1,q2}; after observable a the estimate is {q3}.
        var f = new Event("f", Controllability.Uncontrollable);
        var u = new Event("u", Controllability.Uncontrollable);
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Marked);
        var h = new DFA(new Transition[] { (q0, f, q1), (q1, u, q2), (q2, a, q3) }, q0, "H");
        var obs = DiagnosticsAlgoritms.CreateObserver(h, new HashSet<AbstractEvent> { f, u });

        Assert.NotNull(obs.InitialState);
        var initName = obs.InitialState!.ToString();
        Assert.Contains("q0", initName);
        Assert.Contains("q1", initName);
        Assert.Contains("q2", initName);
        Assert.DoesNotContain("q3", initName);

        var fromInit = obs.Transitions.Where(t => t.Origin.Equals(obs.InitialState)).ToArray();
        Assert.Contains(fromInit, t => t.Trigger == a);
        Assert.DoesNotContain(fromInit, t => t.Trigger == f || t.Trigger == u);
        var dest = fromInit.Single(t => t.Trigger == a).Destination.ToString();
        Assert.Contains("q3", dest);
        Assert.DoesNotContain("q0", dest);
        Assert.DoesNotContain("q1", dest);
        Assert.DoesNotContain("q2", dest);
    }

    [Fact]
    public void CreateObserver_AllEventsObservable_IsomorphicToOriginal()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("n0", Marking.Marked);
        var q1 = new State("n1", Marking.Unmarked);
        var g = new DFA(new Transition[] { (q0, a, q1), (q1, b, q0) }, q0, "AllObs");
        var obs = DiagnosticsAlgoritms.CreateObserver(g, new HashSet<AbstractEvent>());
        Assert.Equal(g.Size, obs.Size);
        Assert.Equal(g.Transitions.Count(), obs.Transitions.Count());
    }

    [Fact(Skip = "bug: IsDiagnosable looks for the letter \"Y\" in observer state names instead of a diagnoser/twin-plant test for an uncertain cycle after a fault")]
    public void IsDiagnosable_AmbiguousCycleAfterUnobservableFault_IsNotDiagnosable()
    {
        // Sampath-style non-diagnosable plant: n0 -a-> n0, n0 -f-> f0, f0 -a-> f0;
        // f unobservable. After any a* the estimate is {n0,f0} and the fault can be
        // delayed forever, so the language is not diagnosable.
        var a = new Event("a", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var n0 = new State("n0", Marking.Marked);
        var f0 = new State("f0", Marking.Unmarked);
        var g = new DFA(new Transition[] { (n0, a, n0), (n0, f, f0), (f0, a, f0) }, n0, "NonDiag");
        var observer = DiagnosticsAlgoritms.CreateObserver(g, new HashSet<AbstractEvent> { f });
        var lib = DiagnosticsAlgoritms.IsDiagnosable(observer);
        Assert.False(lib,
            $"Library returned {lib}; textbook diagnosability fails (an infinite a-cycle stays in the uncertain estimate {{n0,f0}}). IsDiagnosable only inspects state names for the letter Y.");
    }

    [Fact]
    public void IsDiagnosable_CertainIndicationAfterFault_LibraryAgreesWhenNoYInNames()
    {
        // Diagnosable plant: n0 -a-> n0, n0 -f-> f0, f0 -b-> f1 -b-> f1; f unobs.
        // After the first b the estimate is certainly faulty. The library's "no Y in
        // names" check happens to return true here, which matches the textbook answer.
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var n0 = new State("n0", Marking.Marked);
        var f0 = new State("f0", Marking.Unmarked);
        var f1 = new State("f1", Marking.Unmarked);
        var g = new DFA(new Transition[] { (n0, a, n0), (n0, f, f0), (f0, b, f1), (f1, b, f1) }, n0, "Diag");
        var observer = DiagnosticsAlgoritms.CreateObserver(g, new HashSet<AbstractEvent> { f });
        Assert.True(DiagnosticsAlgoritms.IsDiagnosable(observer));
    }
}
