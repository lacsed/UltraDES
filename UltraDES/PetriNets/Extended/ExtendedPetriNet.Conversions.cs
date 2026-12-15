#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

public sealed partial class ExtendedPetriNet
{
    /// <summary>
    /// Converts the reachable state space of this extended Petri net from <paramref name="m0"/> into a
    /// language-equivalent <see cref="DeterministicFiniteAutomaton"/> over event labels.
    /// </summary>
    /// <param name="m0">
    /// The finite initial marking. Must not be <c>null</c> and must not contain <c>ω</c> (<c>null</c>) token counts.
    /// </param>
    /// <param name="eventOf">
    /// Optional labelling function mapping each transition to an <see cref="AbstractEvent"/>. When <c>null</c>,
    /// every transition <c>t</c> receives a distinct controllable <see cref="Event"/> named <c>t.ToString()</c>.
    /// When the function returns <c>null</c> for a transition, that transition is treated as silent
    /// (<see cref="Epsilon.EpsilonEvent"/>), which this method rejects (see exceptions).
    /// </param>
    /// <param name="finalMarkings">
    /// Optional set of final markings. A reachable state is marked in the resulting automaton if and only if its
    /// marking belongs to this set. When <c>null</c> (the default), <b>every</b> reachable state is marked, yielding
    /// the prefix-closed (P-type) language.
    /// </param>
    /// <param name="maxMarkings">
    /// Maximum number of distinct reachable markings allowed before throwing
    /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to <c>1_000_000</c>.
    /// </param>
    /// <param name="name">Optional name for the resulting automaton. Defaults to <see cref="Name"/>.</param>
    /// <returns>
    /// A <see cref="DeterministicFiniteAutomaton"/> whose states are named after reachable markings and whose
    /// generated and marked languages equal those of this extended net under the chosen labelling, with the
    /// inhibitor, reset and strict-capacity firing rules respected.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c> tokens.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered. Because inhibitor
    /// nets are Turing-complete (T. Agerwala, "Complete model for representing the coordination of asynchronous
    /// processes", 1974) and reset nets have undecidable reachability in general (C. Dufourd, A. Finkel and
    /// Ph. Schnoebelen, "Reset nets between decidability and undecidability", ICALP 1998), the exploration is
    /// necessarily bounded and an unbounded state space surfaces as this exception.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the labelling is not deterministic: two transitions enabled at the same marking share an event
    /// label, or some transition is silent (epsilon-labelled). Use
    /// <see cref="ToNondeterministicFiniteAutomaton(Marking, Func{Transition, AbstractEvent}, IEnumerable{Marking}, int, string)"/>
    /// (followed by <see cref="NondeterministicFiniteAutomaton.Determinize"/> if a DFA is required) instead.
    /// </exception>
    /// <remarks>
    /// Breadth-first exploration with <see cref="TryFire(Marking, Transition, out Marking)"/>, mirroring
    /// <see cref="Reachable(Marking, int)"/>; the automaton embedding follows C. G. Cassandras and S. Lafortune,
    /// <em>Introduction to Discrete Event Systems</em>, 2nd ed., Springer, 2008, §4.2–4.3.
    /// </remarks>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton(
        Marking m0,
        Func<Transition, AbstractEvent?>? eventOf = null,
        IEnumerable<Marking>? finalMarkings = null,
        int maxMarkings = 1_000_000,
        string? name = null)
    {
        var (initial, markings, edges) = Explore(m0, maxMarkings);
        return PetriAutomatonConverter.ToDfa(
            name ?? Name, initial, markings, edges, eventOf, finalMarkings, _places);
    }

    /// <summary>
    /// Converts the reachable state space of this extended Petri net from <paramref name="m0"/> into a
    /// language-equivalent <see cref="NondeterministicFiniteAutomaton"/> over event labels, allowing shared labels
    /// and silent transitions.
    /// </summary>
    /// <param name="m0">
    /// The finite initial marking. Must not be <c>null</c> and must not contain <c>ω</c> (<c>null</c>) token counts.
    /// </param>
    /// <param name="eventOf">
    /// Optional labelling function mapping each transition to an <see cref="AbstractEvent"/>. When <c>null</c>,
    /// every transition <c>t</c> receives a distinct controllable <see cref="Event"/> named <c>t.ToString()</c>.
    /// When the function returns <c>null</c> for a transition, that transition becomes an epsilon transition
    /// (<see cref="Epsilon.EpsilonEvent"/>). Distinct transitions may share the same event label.
    /// </param>
    /// <param name="finalMarkings">
    /// Optional set of final markings. A reachable state is marked in the resulting automaton if and only if its
    /// marking belongs to this set. When <c>null</c> (the default), <b>every</b> reachable state is marked, yielding
    /// the prefix-closed (P-type) language.
    /// </param>
    /// <param name="maxMarkings">
    /// Maximum number of distinct reachable markings allowed before throwing
    /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to <c>1_000_000</c>.
    /// </param>
    /// <param name="name">Optional name for the resulting automaton. Defaults to <see cref="Name"/>.</param>
    /// <returns>
    /// A <see cref="NondeterministicFiniteAutomaton"/> whose states are named after reachable markings and whose
    /// generated and marked languages equal those of this extended net under the chosen labelling.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c> tokens.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered (see
    /// <see cref="ToDeterministicFiniteAutomaton(Marking, Func{Transition, AbstractEvent}, IEnumerable{Marking}, int, string)"/>
    /// for why the exploration of extended nets is necessarily bounded).
    /// </exception>
    /// <remarks>
    /// Apply <see cref="NondeterministicFiniteAutomaton.Determinize"/> to obtain a language-equivalent DFA.
    /// </remarks>
    public NondeterministicFiniteAutomaton ToNondeterministicFiniteAutomaton(
        Marking m0,
        Func<Transition, AbstractEvent?>? eventOf = null,
        IEnumerable<Marking>? finalMarkings = null,
        int maxMarkings = 1_000_000,
        string? name = null)
    {
        var (initial, markings, edges) = Explore(m0, maxMarkings);
        return PetriAutomatonConverter.ToNfa(
            name ?? Name, initial, markings, edges, eventOf, finalMarkings, _places);
    }

    private (Marking Initial, List<Marking> Markings, List<(Marking Source, Transition Transition, Marking Target)> Edges)
        Explore(Marking m0, int maxMarkings)
    {
        ValidateFiniteMarking(m0, nameof(m0));
        if (maxMarkings < 1)
            throw new ArgumentOutOfRangeException(nameof(maxMarkings), "Maximum markings limit must be at least 1.");

        var visited = new HashSet<Marking> { m0 };
        var markings = new List<Marking> { m0 };
        var edges = new List<(Marking, Transition, Marking)>();
        var queue = new Queue<Marking>();
        queue.Enqueue(m0);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var t in _transitions)
            {
                if (!TryComputeNext(current, t, out var next))
                    continue;

                if (visited.Add(next))
                {
                    if (visited.Count > maxMarkings)
                        throw new StateSpaceLimitExceededException(maxMarkings);

                    markings.Add(next);
                    queue.Enqueue(next);
                }

                edges.Add((current, t, next));
            }
        }

        return (m0, markings, edges);
    }
}
