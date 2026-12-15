#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.Efa;

namespace UltraDES;

public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Views this deterministic finite automaton as a <see cref="NondeterministicFiniteAutomaton"/> with the same
    /// transitions, initial state and name.
    /// </summary>
    /// <returns>
    /// A <see cref="NondeterministicFiniteAutomaton"/> whose transition relation, initial state and name are those
    /// of this automaton (every DFA is trivially an NFA). Determinizing the result recovers a language-equivalent
    /// DFA.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when this automaton is empty (<see cref="Size"/> is <c>0</c> or <see cref="InitialState"/> is
    /// <c>null</c>).
    /// </exception>
    /// <remarks>
    /// O(1) construction: the NFA stores the (lazily evaluated) <see cref="Transitions"/> sequence of this
    /// automaton by reference. Reference: J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata
    /// Theory, Languages, and Computation", 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006), §2.3.
    /// </remarks>
    public NondeterministicFiniteAutomaton ToNondeterministicFiniteAutomaton()
    {
        if (IsEmpty() || InitialState is null)
            throw new InvalidOperationException(
                "Cannot convert an empty automaton (with no initial state) to a nondeterministic automaton.");

        return new NondeterministicFiniteAutomaton(Transitions, InitialState, Name);
    }

    /// <summary>
    /// Converts this deterministic finite automaton into an equivalent <see cref="ExtendedFiniteAutomaton"/>
    /// without variables.
    /// </summary>
    /// <param name="name">
    /// Optional name for the EFA. Defaults to <see cref="Name"/> when non-empty, otherwise <c>"EFA"</c> (EFA names
    /// must be non-empty).
    /// </param>
    /// <returns>
    /// An <see cref="ExtendedFiniteAutomaton"/> with one location per state of this automaton (locations are named
    /// after the states and disambiguated with a <c>#suffix</c> when two states share a name), the same initial
    /// state and marked states, one unguarded, update-free transition per automaton transition, and the same event
    /// alphabet including controllability (events without transitions are added with
    /// <see cref="ExtendedFiniteAutomaton.AddEvents(AbstractEvent[])"/> so they keep blocking in compositions).
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when this automaton is empty (<see cref="Size"/> is <c>0</c> or <see cref="InitialState"/> is
    /// <c>null</c>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Embedding of an ordinary automaton into the EFA formalism of Sköldstam, Åkesson and Fabian, "Modeling of
    /// discrete event systems using finite automata with variables", 46th IEEE Conference on Decision and Control,
    /// 2007, pp. 3387–3392, doi:10.1109/CDC.2007.4434894 (the variable-free special case).
    /// </para>
    /// <para>
    /// Round trip: <c>dfa.ToExtendedFiniteAutomaton().Flatten()</c> is language-equivalent to this automaton
    /// (isomorphic to its <see cref="AccessiblePart"/>). Runs in O(|Q| + |delta| + |Sigma|) time.
    /// </para>
    /// </remarks>
    public ExtendedFiniteAutomaton ToExtendedFiniteAutomaton(string? name = null)
    {
        if (IsEmpty() || InitialState is null)
            throw new InvalidOperationException(
                "Cannot convert an empty automaton (with no initial state) to an extended finite automaton.");

        var locationByState = new Dictionary<AbstractState, string>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);

        string LocationOf(AbstractState state)
        {
            if (locationByState.TryGetValue(state, out var location))
                return location;

            var baseName = state.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(baseName))
                baseName = "l";

            var candidate = baseName;
            var suffix = 1;
            while (!usedNames.Add(candidate))
                candidate = $"{baseName}#{suffix++}";

            locationByState.Add(state, candidate);
            return candidate;
        }

        var states = States.ToList();
        foreach (var s in states)
            LocationOf(s);

        var initialLocation = LocationOf(InitialState);
        var markedLocations = MarkedStates.Select(LocationOf).ToList();
        var efaName = name ?? (string.IsNullOrEmpty(Name) ? "EFA" : Name);

        var efa = new ExtendedFiniteAutomaton(
            efaName, states.Select(LocationOf).ToList(), initialLocation, markedLocations);

        foreach (var t in Transitions)
            efa.AddTransition(LocationOf(t.Origin), t.Trigger, LocationOf(t.Destination));

        efa.AddEvents(Events.ToArray());
        return efa;
    }

    /// <summary>
    /// Wraps this automaton, converted with <see cref="ToExtendedFiniteAutomaton(string)"/>, as the single plant
    /// of a new <see cref="EfaSystem"/>.
    /// </summary>
    /// <returns>
    /// An <see cref="EfaSystem"/> with one plant (the variable-free EFA image of this automaton) and no
    /// specifications, ready for <see cref="EfaSystem.AddSpecification(ExtendedFiniteAutomaton)"/> or synthesis.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when this automaton is empty (<see cref="Size"/> is <c>0</c> or <see cref="InitialState"/> is
    /// <c>null</c>).
    /// </exception>
    /// <remarks>
    /// Convenience entry point for the EFA workflow of Sköldstam, Åkesson and Fabian (CDC 2007,
    /// doi:10.1109/CDC.2007.4434894); see also <see cref="EfaSystem.FromAutomata(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton})"/>
    /// for building a whole plant/specification system from ordinary automata.
    /// </remarks>
    public EfaSystem ToEfaSystem() => new EfaSystem().AddPlant(ToExtendedFiniteAutomaton());
}
