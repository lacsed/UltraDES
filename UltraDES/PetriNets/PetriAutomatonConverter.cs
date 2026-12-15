#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AutomatonMarking = UltraDES.Marking;
using AutomatonTransition = UltraDES.Transition;

namespace UltraDES.PetriNets;

/// <summary>
/// Shared construction of automata from an explored Petri net reachability graph, used by
/// <see cref="PetriNet"/> and <see cref="ExtendedPetriNet"/> conversion methods.
/// </summary>
/// <remarks>
/// Implements the reachability-graph embedding of a marked Petri net into a finite automaton
/// (C. G. Cassandras and S. Lafortune, <em>Introduction to Discrete Event Systems</em>, 2nd ed., Springer, 2008,
/// §4.2–4.3; T. Murata, "Petri nets: Properties, analysis and applications", <em>Proceedings of the IEEE</em>,
/// 77(4):541–580, 1989, §IV, doi:10.1109/5.24143). States are named after markings, transitions carry the event
/// labels supplied by the caller (or a default controllable event named after the transition), and a state is
/// marked exactly when its marking belongs to the final-marking set (or always, when no set is given).
/// </remarks>
internal static class PetriAutomatonConverter
{
    /// <summary>
    /// Builds a <see cref="NondeterministicFiniteAutomaton"/> from explored markings and firing edges, allowing
    /// shared event labels and silent (epsilon) transitions.
    /// </summary>
    internal static NondeterministicFiniteAutomaton ToNfa(
        string name,
        Marking initialMarking,
        IEnumerable<Marking> markings,
        IEnumerable<(Marking Source, Transition Transition, Marking Target)> edges,
        Func<Transition, AbstractEvent?>? eventOf,
        IEnumerable<Marking>? finalMarkings,
        IReadOnlyList<Place> orderedPlaces)
    {
        var (initial, transitions) = Build(
            initialMarking, markings, edges, eventOf, finalMarkings, orderedPlaces, requireDeterministic: false);
        return new NondeterministicFiniteAutomaton(transitions, initial, name);
    }

    /// <summary>
    /// Builds a <see cref="DeterministicFiniteAutomaton"/> from explored markings and firing edges, throwing
    /// <see cref="InvalidOperationException"/> when the labelling induces silent or nondeterministic behaviour.
    /// </summary>
    internal static DeterministicFiniteAutomaton ToDfa(
        string name,
        Marking initialMarking,
        IEnumerable<Marking> markings,
        IEnumerable<(Marking Source, Transition Transition, Marking Target)> edges,
        Func<Transition, AbstractEvent?>? eventOf,
        IEnumerable<Marking>? finalMarkings,
        IReadOnlyList<Place> orderedPlaces)
    {
        var (initial, transitions) = Build(
            initialMarking, markings, edges, eventOf, finalMarkings, orderedPlaces, requireDeterministic: true);
        return new DeterministicFiniteAutomaton(transitions, initial, name);
    }

    private static (State Initial, List<AutomatonTransition> Edges) Build(
        Marking initialMarking,
        IEnumerable<Marking> markings,
        IEnumerable<(Marking Source, Transition Transition, Marking Target)> edges,
        Func<Transition, AbstractEvent?>? eventOf,
        IEnumerable<Marking>? finalMarkings,
        IReadOnlyList<Place> orderedPlaces,
        bool requireDeterministic)
    {
        var finals = finalMarkings is null ? null : new HashSet<Marking>(finalMarkings);
        var stateMap = new Dictionary<Marking, State>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var defaultEvents = new Dictionary<Transition, AbstractEvent>();

        State GetState(Marking m)
        {
            if (stateMap.TryGetValue(m, out var existing))
                return existing;

            var baseName = orderedPlaces.Count > 0
                ? string.Join(" | ", orderedPlaces.Select(p => $"{p}: {m[p]!.Value}"))
                : "{}";
            var alias = baseName;
            var suffix = 1;
            while (!usedNames.Add(alias))
                alias = $"{baseName}#{suffix++}";

            var flag = finals is null || finals.Contains(m) ? AutomatonMarking.Marked : AutomatonMarking.Unmarked;
            var state = new State(alias, flag);
            stateMap.Add(m, state);
            return state;
        }

        AbstractEvent EventOf(Transition t)
        {
            if (eventOf is not null)
                return eventOf(t) ?? Epsilon.EpsilonEvent;

            if (!defaultEvents.TryGetValue(t, out var defaultEvent))
            {
                defaultEvent = new Event(t.ToString(), Controllability.Controllable);
                defaultEvents.Add(t, defaultEvent);
            }
            return defaultEvent;
        }

        var initial = GetState(initialMarking);
        foreach (var m in markings)
            GetState(m);

        var result = new List<AutomatonTransition>();
        var seenEdges = new HashSet<(State Origin, AbstractEvent Trigger, State Destination)>();
        var firstTransitionOfPair = new Dictionary<(State Origin, AbstractEvent Trigger), Transition>();

        foreach (var (source, transition, target) in edges)
        {
            var originState = GetState(source);
            var destState = GetState(target);
            var ev = EventOf(transition);

            if (requireDeterministic)
            {
                if (ev.Equals(Epsilon.EpsilonEvent))
                    throw new InvalidOperationException(
                        $"Transition '{transition}' is silent (epsilon-labelled), which a DeterministicFiniteAutomaton " +
                        "cannot represent directly. Use ToNondeterministicFiniteAutomaton(...) and its Determinize " +
                        "property (or ToLabeledPetriNet(...).ToDeterministicFiniteAutomaton()) instead.");

                var pair = (originState, ev);
                if (firstTransitionOfPair.TryGetValue(pair, out var previous))
                    throw new InvalidOperationException(
                        $"Transitions '{previous}' and '{transition}' are both enabled at marking '{source}' and share " +
                        $"the event label '{ev}', so the result would be nondeterministic. " +
                        "Use ToNondeterministicFiniteAutomaton(...) instead.");
                firstTransitionOfPair.Add(pair, transition);
            }

            if (seenEdges.Add((originState, ev, destState)))
                result.Add(new AutomatonTransition(originState, ev, destState));
        }

        return (initial, result);
    }
}
