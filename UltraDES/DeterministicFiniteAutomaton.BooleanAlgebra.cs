using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

partial class DeterministicFiniteAutomaton
{
    /// <summary>Completes the transition function without changing the marked language.</summary>
    /// <param name="alphabet">Additional events to include, or null for just this automaton's events.</param>
    /// <param name="sinkState">An optional fresh state for missing transitions. Its unmarked version is used.</param>
    /// <returns>A complete copy with one absorbing unmarked sink if needed. For a zero-state DFA the sink is initial.</returns>
    /// <exception cref="ArgumentException">The alphabet contains null, or the required sink would equal an existing state.</exception>
    /// <remarks>Every state, including each disconnected state, has one successor per event in the union alphabet.
    /// Completion can enlarge the generated language. See J. E. Hopcroft and J. D. Ullman,
    /// Introduction to Automata Theory, Languages, and Computation, Addison-Wesley, 1979.</remarks>
    public DFA Totalize(IEnumerable<AbstractEvent> alphabet = null, AbstractState sinkState = null)
    {
        var events = LanguageAlphabet(Events, alphabet);
        var states = States.ToArray();
        var transitions = new List<Transition>();
        AbstractState sink = null;

        AbstractState GetSink()
        {
            if (sink != null) return sink;
            var used = new HashSet<AbstractState>(states);
            if (sinkState != null)
            {
                sink = sinkState.ToUnmarked;
                if (used.Contains(sink))
                    throw new ArgumentException("The sink must be a fresh state.", nameof(sinkState));
            }
            else
            {
                sink = new State("sink");
                for (var i = 1; used.Contains(sink); i++) sink = new State($"sink#{i}");
            }
            return sink;
        }

        var initial = InitialState ?? GetSink();
        foreach (var state in states)
            foreach (var e in events)
                transitions.Add(new Transition(state, e, TryStep(state, e, out var next) ? next : GetSink()));

        if (sink != null)
            foreach (var e in events) transitions.Add(new Transition(sink, e, sink));

        return FromTransitionList(transitions, initial, $"Total({Name})", events);
    }

    /// <summary>Complements the marked language over a completed alphabet.</summary>
    /// <param name="alphabet">Additional events, or null to use the current alphabet.</param>
    /// <returns>A total DFA marking exactly the words over the union alphabet not marked here.</returns>
    /// <exception cref="ArgumentException">The alphabet contains a null event.</exception>
    /// <remarks>The rejecting sink introduced by completion becomes accepting. In particular, the complement
    /// of the empty language marks all words, including epsilon. See J. E. Hopcroft and J. D. Ullman,
    /// Introduction to Automata Theory, Languages, and Computation, Addison-Wesley, 1979.</remarks>
    public DFA Complement(IEnumerable<AbstractEvent> alphabet = null)
    {
        var result = Totalize(alphabet);
        // Totalize owns a fresh, single-component state array. Its edges refer to indices, not state objects.
        var states = result._statesList[0];
        for (var i = 0; i < states.Length; i++)
            states[i] = states[i].IsMarked ? states[i].ToUnmarked : states[i].ToMarked;
        result.Name = $"Complement({Name})";
        return result;
    }

    /// <summary>Subtracts the other automaton's marked language from this one.</summary>
    /// <param name="other">The automaton whose marked words are excluded.</param>
    /// <param name="alphabet">Optional events in addition to both operand alphabets.</param>
    /// <returns>A DFA marking exactly the words marked here but not by <paramref name="other"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains a null event.</exception>
    /// <remarks>The synchronous product intersects the left language with the right complement over the
    /// union alphabet. See J. E. Hopcroft and J. D. Ullman, Introduction to Automata Theory, Languages, and
    /// Computation, Addison-Wesley, 1979.</remarks>
    public DFA Difference(DFA other, IEnumerable<AbstractEvent> alphabet = null)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        var events = LanguageAlphabet(Events.Concat(other.Events), alphabet);
        var name = $"Difference({Name},{other.Name})";
        if (IsEmpty()) return FromTransitionList(Array.Empty<Transition>(), new State("empty"), name, events);
        var result = ProductWith(other.Complement(events));
        result.Name = name;
        return result;
    }

    /// <summary>Constructs the symmetric difference of the two marked languages.</summary>
    /// <param name="other">The second automaton.</param>
    /// <param name="alphabet">Optional events in addition to both operand alphabets.</param>
    /// <returns>A total DFA marking a word exactly when one, but not both, of the operands marks it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains a null event.</exception>
    /// <remarks>Exclusive-or marking on the completed product realizes the union of the two directional
    /// differences in one traversal. See J. E. Hopcroft and J. D. Ullman, Introduction to Automata Theory,
    /// Languages, and Computation, Addison-Wesley, 1979.</remarks>
    public DFA SymmetricDifference(DFA other, IEnumerable<AbstractEvent> alphabet = null)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        var events = LanguageAlphabet(Events.Concat(other.Events), alphabet);
        var product = Totalize(events).ProductWith(other.Totalize(events));
        return RelabelLanguageStates(product, events, $"SymmetricDifference({Name},{other.Name})",
            pair => pair.S[0].IsMarked != pair.S[1].IsMarked);
    }

    /// <summary>Checks whether the marked language equals the set of all words over a given alphabet.</summary>
    /// <param name="alphabet">The exact alphabet to test, possibly empty.</param>
    /// <param name="witness">A shortest word in exactly one of the two languages; empty on success.</param>
    /// <returns>True if the marked language equals the alphabet's Kleene star, including epsilon.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="alphabet"/> is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains a null event.</exception>
    /// <remarks>Comparison with a one-state accepting DFA also detects marked words outside the supplied
    /// alphabet. A false result with an empty witness means epsilon is not marked. See J. E. Hopcroft and
    /// J. D. Ullman, Introduction to Automata Theory, Languages, and Computation, Addison-Wesley, 1979.</remarks>
    public bool IsUniversal(IEnumerable<AbstractEvent> alphabet, out IReadOnlyList<AbstractEvent> witness)
    {
        if (alphabet is null) throw new ArgumentNullException(nameof(alphabet));
        var events = LanguageAlphabet(Array.Empty<AbstractEvent>(), alphabet);
        var start = new State("all", Marking.Marked);
        var loops = events.Select(e => new Transition(start, e, start)).ToArray();
        return IsMarkedLanguageEquivalent(FromTransitionList(loops, start, "Sigma*", events), out witness);
    }

    /// <summary>Concatenates the marked language of this automaton with that of another.</summary>
    /// <param name="other">The automaton accepting the second factor.</param>
    /// <returns>A DFA accepting every split xy with x marked here and y marked by <paramref name="other"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    /// <remarks>Disjoint copies prevent accidental identification of equally named states. Only the right
    /// copy retains its markers. Epsilon edges allow a split at every left marker, including the initial
    /// state if marked. Determinization may create exponentially many subsets. See M. O. Rabin and D. Scott,
    /// Finite Automata and Their Decision Problems, IBM Journal of Research and Development 3(2), 1959;
    /// J. E. Hopcroft and J. D. Ullman, Introduction to Automata Theory, Languages, and Computation, Addison-Wesley, 1979.</remarks>
    public DFA Concatenate(DFA other)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        var name = $"Concat({Name},{other.Name})";
        var events = Events.Union(other.Events).ToArray();
        if (IsEmpty() || other.IsEmpty())
            return FromTransitionList(Array.Empty<Transition>(), new State("empty"), name, events);

        var transitions = new List<Transition>();
        var left = CopyLanguageFactor(transitions, "L", keepMarkers: false);
        var right = other.CopyLanguageFactor(transitions, "R", keepMarkers: true);
        var secondStart = right[other.InitialState];
        foreach (var marker in MarkedStates)
            transitions.Add(new Transition(left[marker], Epsilon.EpsilonEvent, secondStart));

        var nfa = new NondeterministicFiniteAutomaton(transitions, left[InitialState], name);
        return RelabelLanguageStates(nfa.Determinize, events, name, s => s.IsMarked);
    }

    /// <summary>Constructs the Kleene star of the marked language.</summary>
    /// <returns>A DFA marking all finite concatenations of marked words, including the empty concatenation.</returns>
    /// <remarks>A fresh marked start accepts epsilon without making an unmarked old start accepting.
    /// Epsilon edges from the new start and each old marker to the old start permit repetition. The subset
    /// construction handles epsilon cycles and can require exponentially many states. For the empty language
    /// the result marks only epsilon. See S. C. Kleene, Representation of Events in Nerve Nets and Finite
    /// Automata, Automata Studies, Princeton University Press, 1956; M. O. Rabin and D. Scott, Finite Automata
    /// and Their Decision Problems, IBM Journal of Research and Development 3(2), 1959.</remarks>
    public DFA KleeneStar()
    {
        var name = $"Star({Name})";
        var start = new State("start", Marking.Marked);
        if (IsEmpty()) return FromTransitionList(Array.Empty<Transition>(), start, name, Events);

        var transitions = new List<Transition>();
        var body = CopyLanguageFactor(transitions, "Q", keepMarkers: true);
        var oldStart = body[InitialState];
        transitions.Add(new Transition(start, Epsilon.EpsilonEvent, oldStart));
        foreach (var marker in MarkedStates)
            transitions.Add(new Transition(body[marker], Epsilon.EpsilonEvent, oldStart));

        var nfa = new NondeterministicFiniteAutomaton(transitions, start, name);
        return RelabelLanguageStates(nfa.Determinize, Events, name, s => s.IsMarked);
    }

    private Dictionary<AbstractState, AbstractState> CopyLanguageFactor(List<Transition> transitions,
        string prefix, bool keepMarkers)
    {
        var copy = new Dictionary<AbstractState, AbstractState>();
        foreach (var state in States)
            copy.Add(state, new State($"{prefix}{copy.Count}", keepMarkers ? state.Marking : Marking.Unmarked));
        foreach (var t in Transitions)
            transitions.Add(new Transition(copy[t.Origin], t.Trigger, copy[t.Destination]));
        return copy;
    }

    // Give each reachable product/subset a unique atomic identity and retain even unused alphabet symbols.
    private static DFA RelabelLanguageStates(DFA source, IEnumerable<AbstractEvent> alphabet, string name,
        Func<AbstractState, bool> accepts)
    {
        var map = new Dictionary<AbstractState, AbstractState>();
        foreach (var state in source.States)
            map.Add(state, new State($"q{map.Count}", accepts(state) ? Marking.Marked : Marking.Unmarked));
        var transitions = source.Transitions.Select(t => new Transition(map[t.Origin], t.Trigger, map[t.Destination]));
        return FromTransitionList(transitions.ToArray(), map[source.InitialState], name, alphabet);
    }

    private static AbstractEvent[] LanguageAlphabet(IEnumerable<AbstractEvent> required, IEnumerable<AbstractEvent> alphabet)
    {
        var events = required.Union(alphabet ?? Array.Empty<AbstractEvent>()).ToArray();
        if (events.Any(e => e is null))
            throw new ArgumentException("The alphabet cannot contain null events.", nameof(alphabet));
        return events;
    }
}
