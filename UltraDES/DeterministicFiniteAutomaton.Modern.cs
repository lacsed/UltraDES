#nullable enable

using System.Collections.Generic;

namespace UltraDES;

/// <summary>
/// Modern C# conveniences for <see cref="DeterministicFiniteAutomaton"/>.
/// </summary>
public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Deconstructs this automaton into its state set, event alphabet, and initial state.
    /// </summary>
    /// <param name="states">When this method returns, contains <see cref="States"/>.</param>
    /// <param name="events">When this method returns, contains <see cref="Events"/>.</param>
    /// <param name="initial">
    /// When this method returns, contains <see cref="InitialState"/>, or <c>null</c> if the automaton is empty.
    /// </param>
    public void Deconstruct(
        out IEnumerable<AbstractState> states,
        out IEnumerable<AbstractEvent> events,
        out AbstractState? initial)
    {
        states = States;
        events = Events;
        initial = InitialState;
    }
}
