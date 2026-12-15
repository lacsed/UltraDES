#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using PetriArc = UltraDES.PetriNets.Arc;
using PetriLabeledNet = UltraDES.PetriNets.LabeledPetriNet;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriNet = UltraDES.PetriNets.PetriNet;
using PetriPlace = UltraDES.PetriNets.Place;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES;

public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Converts this deterministic finite automaton into an equivalent state-machine
    /// <see cref="PetriLabeledNet"/>.
    /// </summary>
    /// <returns>
    /// A safe (1-bounded) state-machine <see cref="PetriLabeledNet"/> having one <see cref="PetriPlace"/> per
    /// automaton state, one <see cref="PetriTransition"/> per automaton transition labelled with its trigger event,
    /// a single token in the place corresponding to <see cref="InitialState"/>, and one final marking per marked
    /// state (with a single token in that state's place).
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when this automaton is empty (<see cref="Size"/> is <c>0</c> or <see cref="InitialState"/> is
    /// <c>null</c>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Implements the classical DFA-to-state-machine Petri net embedding (C. G. Cassandras and S. Lafortune,
    /// <em>Introduction to Discrete Event Systems</em>, 2nd ed., Springer, 2008, §4.2; T. Murata, "Petri nets:
    /// Properties, analysis and applications", <em>Proceedings of the IEEE</em>, 77(4):541–580, 1989, §III-A,
    /// doi:10.1109/5.24143).
    /// </para>
    /// <para>
    /// Every transition has exactly one input place and one output place (unit arc weights), so the total token
    /// count is invariant and equal to <c>1</c>. Converting the resulting net back via
    /// <see cref="PetriLabeledNet.ToDeterministicFiniteAutomaton(int)"/> yields a DFA that is language-equivalent
    /// to this automaton (and isomorphic to its <see cref="AccessiblePart"/>).
    /// </para>
    /// </remarks>
    public PetriLabeledNet ToPetriNet()
    {
        if (IsEmpty() || InitialState is null)
        {
            throw new InvalidOperationException(
                "Cannot convert an empty automaton (with no initial state) to a Petri net.");
        }

        var placeByState = new Dictionary<AbstractState, PetriPlace>();
        var usedPlaceNames = new HashSet<string>(StringComparer.Ordinal);

        PetriPlace GetOrCreatePlace(AbstractState state)
        {
            if (placeByState.TryGetValue(state, out var place))
                return place;

            var baseName = state.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(baseName))
                baseName = "q";

            var name = baseName;
            var suffix = 1;
            while (!usedPlaceNames.Add(name))
                name = $"{baseName}#{suffix++}";

            place = new PetriPlace(name);
            placeByState.Add(state, place);
            return place;
        }

        foreach (var s in States)
            GetOrCreatePlace(s);

        var initialPlace = GetOrCreatePlace(InitialState);

        var arcs = new List<PetriArc>();
        var labels = new Dictionary<PetriTransition, AbstractEvent>();
        var usedTransitionNames = new HashSet<string>(StringComparer.Ordinal);
        var transitionIndex = 0;

        foreach (var tr in Transitions)
        {
            var originPlace = GetOrCreatePlace(tr.Origin);
            var destPlace = GetOrCreatePlace(tr.Destination);

            var baseTransName = $"{originPlace}--{tr.Trigger}-->{destPlace}";
            var transName = baseTransName;
            while (!usedTransitionNames.Add(transName))
                transName = $"{baseTransName}#{++transitionIndex}";

            var pt = new PetriTransition(transName);
            arcs.Add(new PetriArc(originPlace, pt, 1u));
            arcs.Add(new PetriArc(pt, destPlace, 1u));
            labels.Add(pt, tr.Trigger);
        }

        var net = new PetriNet(arcs, Name ?? string.Empty);
        var initialMarking = new PetriMarking(new[] { (initialPlace, 1u) });
        var finalMarkings = MarkedStates
            .Select(ms => new PetriMarking(new[] { (GetOrCreatePlace(ms), 1u) }))
            .ToList();

        return new PetriLabeledNet(net, labels, initialMarking, finalMarkings, Name);
    }
}
