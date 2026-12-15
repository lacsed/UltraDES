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

public partial class NondeterministicFiniteAutomaton
{
    /// <summary>
    /// Converts this nondeterministic finite automaton into a language-equivalent
    /// <see cref="DeterministicFiniteAutomaton"/> via the subset construction with epsilon-closure.
    /// </summary>
    /// <returns>
    /// The same result as <see cref="Determinize"/>: a newly constructed
    /// <see cref="DeterministicFiniteAutomaton"/> named <c>P(Name)</c> whose generated and marked languages equal
    /// those of this automaton.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <see cref="Transitions"/> or <see cref="InitialState"/> is <c>null</c>, or any transition has a
    /// <c>null</c> origin, destination or trigger.
    /// </exception>
    /// <remarks>
    /// Method alias of the <see cref="Determinize"/> property, provided for a uniform <c>ToX()</c> conversion API.
    /// Recomputed on every call (not cached); worst-case time and space are exponential in the number of states
    /// (subset construction). References: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event
    /// Systems", 2nd ed., Springer, 2008, doi:10.1007/978-0-387-68612-7; J. E. Hopcroft, R. Motwani and J. D.
    /// Ullman, "Introduction to Automata Theory, Languages, and Computation", 2nd/3rd ed., Addison-Wesley/Pearson
    /// (2001/2006).
    /// </remarks>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton() => Determinize;

    /// <summary>
    /// Converts this nondeterministic finite automaton into a <see cref="RegularExpression"/> denoting its marked
    /// language, by determinization followed by state elimination.
    /// </summary>
    /// <returns>
    /// A <see cref="RegularExpression"/> whose language equals the marked language <c>Lm</c> of this automaton
    /// (with <see cref="Epsilon.EpsilonEvent"/> interpreted as the empty word).
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <see cref="Transitions"/> or <see cref="InitialState"/> is <c>null</c>, or any transition has a
    /// <c>null</c> origin, destination or trigger.
    /// </exception>
    /// <remarks>
    /// Computes <c>Determinize.ToRegularExpression</c>: subset construction (exponential worst case in the number
    /// of states) followed by Arden's-rule state elimination on the resulting DFA (O(|Q|^3) expression-combination
    /// steps, with possibly exponential expression-tree growth). References: Hopcroft, Motwani and Ullman (2001/2006);
    /// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008,
    /// doi:10.1007/978-0-387-68612-7.
    /// </remarks>
    public RegularExpression ToRegularExpression() => Determinize.ToRegularExpression;

    /// <summary>
    /// Converts this nondeterministic finite automaton into an equivalent state-machine
    /// <see cref="PetriLabeledNet"/>.
    /// </summary>
    /// <returns>
    /// A safe (1-bounded) state-machine <see cref="PetriLabeledNet"/> with one <see cref="PetriPlace"/> per state
    /// (including <see cref="InitialState"/> even when it has no incident transitions), one
    /// <see cref="PetriTransition"/> per automaton transition labelled with its trigger event (epsilon transitions
    /// are labelled with <see cref="Epsilon.EpsilonEvent"/>, i.e. silent), a single token in the place of
    /// <see cref="InitialState"/>, and one final marking per marked state (a single token in that state's place).
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <see cref="InitialState"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
    /// <remarks>
    /// <para>
    /// Classical automaton-to-state-machine Petri net embedding (C. G. Cassandras and S. Lafortune,
    /// <em>Introduction to Discrete Event Systems</em>, 2nd ed., Springer, 2008, §4.2; T. Murata, "Petri nets:
    /// Properties, analysis and applications", <em>Proceedings of the IEEE</em>, 77(4):541–580, 1989, §III-A,
    /// doi:10.1109/5.24143). Every transition has exactly one input place and one output place (unit arc weights),
    /// so the total token count is invariant and equal to <c>1</c>.
    /// </para>
    /// <para>
    /// Because distinct transitions may share an event label (or be silent), the resulting labelled net is in
    /// general nondeterministic; converting it back with
    /// <see cref="PetriLabeledNet.ToDeterministicFiniteAutomaton(int)"/> yields a DFA language-equivalent to
    /// <see cref="Determinize"/>.
    /// </para>
    /// </remarks>
    public PetriLabeledNet ToLabeledPetriNet()
    {
        if (InitialState is null)
            throw new InvalidOperationException(
                "Cannot convert an automaton with no initial state to a Petri net.");
        if (Transitions is null)
            throw new ArgumentNullException(nameof(Transitions));

        var transitions = Transitions as IList<Transition> ?? Transitions.ToList();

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

        foreach (var tr in transitions)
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
        var finalMarkings = States.Union(new[] { InitialState })
            .Where(s => s.IsMarked)
            .Select(s => new PetriMarking(new[] { (GetOrCreatePlace(s), 1u) }))
            .ToList();

        return new PetriLabeledNet(net, labels, initialMarking, finalMarkings, Name);
    }
}
