#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

public partial class PetriNet
{
    /// <summary>
    /// Converts the reachable state space of this Petri net from <paramref name="m0"/> into a language-equivalent
    /// <see cref="DeterministicFiniteAutomaton"/> over event labels.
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
    /// the prefix-closed (P-type) language <c>L(N, M0)</c>.
    /// </param>
    /// <param name="maxMarkings">
    /// Maximum number of distinct reachable markings allowed before throwing
    /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to <c>1_000_000</c>.
    /// </param>
    /// <param name="name">Optional name for the resulting automaton. Defaults to <see cref="PetriNet.Name"/>.</param>
    /// <returns>
    /// A <see cref="DeterministicFiniteAutomaton"/> whose states are named after reachable markings and whose
    /// generated and marked languages equal those of the marked net <c>(N, M0, F)</c> under the chosen labelling.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c> tokens.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered, including when the
    /// net is unbounded from <paramref name="m0"/> (an infinite reachability graph cannot be converted).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the labelling is not deterministic: two transitions enabled at the same marking share an event
    /// label, or some transition is silent (epsilon-labelled). Use
    /// <see cref="ToNondeterministicFiniteAutomaton(Marking, Func{Transition, AbstractEvent}, IEnumerable{Marking}, int, string)"/>
    /// (followed by <see cref="NondeterministicFiniteAutomaton.Determinize"/> if a DFA is required) instead.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Reuses <see cref="ReachabilityGraph(Marking, int)"/> for the breadth-first exploration (T. Murata, "Petri
    /// nets: Properties, analysis and applications", <em>Proceedings of the IEEE</em>, 77(4):541–580, 1989, §IV,
    /// doi:10.1109/5.24143) and embeds the graph into an automaton following C. G. Cassandras and S. Lafortune,
    /// <em>Introduction to Discrete Event Systems</em>, 2nd ed., Springer, 2008, §4.2–4.3.
    /// </para>
    /// <para>
    /// Runs in <c>O(|R| · |T| · (|P| + d) + |E|)</c> time, where <c>|R|</c> is the number of reachable markings,
    /// <c>|E|</c> the number of firing edges, and <c>d</c> the maximum transition degree.
    /// </para>
    /// </remarks>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton(
        Marking m0,
        Func<Transition, AbstractEvent?>? eventOf = null,
        IEnumerable<Marking>? finalMarkings = null,
        int maxMarkings = 1_000_000,
        string? name = null)
    {
        var graph = ReachabilityGraph(m0, maxMarkings);
        var orderedPlaces = Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        return PetriAutomatonConverter.ToDfa(
            name ?? Name ?? string.Empty, graph.Initial, graph.Markings, graph.Edges, eventOf, finalMarkings, orderedPlaces);
    }

    /// <summary>
    /// Converts the reachable state space of this Petri net from <paramref name="m0"/> into a language-equivalent
    /// <see cref="NondeterministicFiniteAutomaton"/> over event labels, allowing shared labels and silent transitions.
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
    /// the prefix-closed (P-type) language <c>L(N, M0)</c>.
    /// </param>
    /// <param name="maxMarkings">
    /// Maximum number of distinct reachable markings allowed before throwing
    /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to <c>1_000_000</c>.
    /// </param>
    /// <param name="name">Optional name for the resulting automaton. Defaults to <see cref="PetriNet.Name"/>.</param>
    /// <returns>
    /// A <see cref="NondeterministicFiniteAutomaton"/> whose states are named after reachable markings and whose
    /// generated and marked languages equal those of the marked net <c>(N, M0, F)</c> under the chosen labelling.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c> tokens.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered, including when the
    /// net is unbounded from <paramref name="m0"/>.
    /// </exception>
    /// <remarks>
    /// Reuses <see cref="ReachabilityGraph(Marking, int)"/> for the exploration (Murata 1989, §IV,
    /// doi:10.1109/5.24143); the automaton embedding follows Cassandras &amp; Lafortune 2008, §4.2–4.3. Apply
    /// <see cref="NondeterministicFiniteAutomaton.Determinize"/> to obtain a language-equivalent DFA.
    /// </remarks>
    public NondeterministicFiniteAutomaton ToNondeterministicFiniteAutomaton(
        Marking m0,
        Func<Transition, AbstractEvent?>? eventOf = null,
        IEnumerable<Marking>? finalMarkings = null,
        int maxMarkings = 1_000_000,
        string? name = null)
    {
        var graph = ReachabilityGraph(m0, maxMarkings);
        var orderedPlaces = Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        return PetriAutomatonConverter.ToNfa(
            name ?? Name ?? string.Empty, graph.Initial, graph.Markings, graph.Edges, eventOf, finalMarkings, orderedPlaces);
    }

    /// <summary>
    /// Wraps this Petri net with an initial marking, an event labelling and optional final markings into a
    /// <see cref="LabeledPetriNet"/>, without exploring the state space.
    /// </summary>
    /// <param name="m0">
    /// The finite initial marking <c>M0</c>. Must not be <c>null</c> and must not contain <c>ω</c> tokens.
    /// </param>
    /// <param name="eventOf">
    /// Optional labelling function mapping each transition to an <see cref="AbstractEvent"/>. Transitions for which
    /// the function returns <c>null</c> (and all transitions when <paramref name="eventOf"/> itself is <c>null</c>)
    /// are left unlabelled, i.e. silent (<see cref="Epsilon.EpsilonEvent"/>).
    /// </param>
    /// <param name="finalMarkings">
    /// Optional set of finite final markings <c>F</c>. Pass <c>null</c> (the default) to mark every reachable
    /// marking (prefix-closed P-type language); pass an explicit collection for an L-type language.
    /// </param>
    /// <returns>
    /// A <see cref="LabeledPetriNet"/> over this net with the given initial marking, labels and final markings,
    /// named after <see cref="PetriNet.Name"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="m0"/> or any element of <paramref name="finalMarkings"/> contains <c>ω</c> tokens,
    /// or when <paramref name="finalMarkings"/> contains a <c>null</c> element.
    /// </exception>
    /// <remarks>
    /// O(|T|) time (one labelling-function call per transition). The returned labelled net can be converted to
    /// automata with <see cref="LabeledPetriNet.ToDeterministicFiniteAutomaton(int)"/> or
    /// <see cref="LabeledPetriNet.ToNondeterministicFiniteAutomaton(int)"/> (Cassandras &amp; Lafortune 2008, §4.2–4.3).
    /// </remarks>
    public LabeledPetriNet ToLabeledPetriNet(
        Marking m0,
        Func<Transition, AbstractEvent?>? eventOf = null,
        IEnumerable<Marking>? finalMarkings = null)
    {
        var labels = new Dictionary<Transition, AbstractEvent>();
        if (eventOf is not null)
        {
            foreach (var t in Transitions)
            {
                var ev = eventOf(t);
                if (ev is not null)
                    labels[t] = ev;
            }
        }

        return new LabeledPetriNet(this, labels, m0, finalMarkings);
    }
}
