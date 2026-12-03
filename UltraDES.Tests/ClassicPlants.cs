using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Tiny textbook plants used by several test classes (Wonham small factory, simple mutex).
/// </summary>
internal static class ClassicPlants
{
    public sealed record SmallFactory(
        DFA M1, DFA M2, DFA Buffer, Event S1, Event F1, Event S2, Event F2);

    /// <summary>
    /// Wonham small factory (capacity-1 buffer):
    /// M1: I1 -s1-> W1 -f1-> I1, I1 marked, s1 controllable, f1 uncontrollable.
    /// M2: I2 -s2-> W2 -f2-> I2, I2 marked, s2 controllable, f2 uncontrollable.
    /// Buffer B: E -f1-> F -s2-> E, E marked (cannot finish M1 when full; cannot start M2 when empty).
    /// </summary>
    public static SmallFactory WonhamSmallFactory()
    {
        var s1 = new Event("s1", Controllability.Controllable);
        var f1 = new Event("f1", Controllability.Uncontrollable);
        var s2 = new Event("s2", Controllability.Controllable);
        var f2 = new Event("f2", Controllability.Uncontrollable);

        var i1 = new State("I1", Marking.Marked);
        var w1 = new State("W1", Marking.Unmarked);
        var i2 = new State("I2", Marking.Marked);
        var w2 = new State("W2", Marking.Unmarked);
        var empty = new State("E", Marking.Marked);
        var full = new State("F", Marking.Unmarked);

        var m1 = new DFA(new Transition[] { (i1, s1, w1), (w1, f1, i1) }, i1, "M1");
        var m2 = new DFA(new Transition[] { (i2, s2, w2), (w2, f2, i2) }, i2, "M2");
        var buffer = new DFA(new Transition[] { (empty, f1, full), (full, s2, empty) }, empty, "B");
        return new SmallFactory(m1, m2, buffer, s1, f1, s2, f2);
    }
}
