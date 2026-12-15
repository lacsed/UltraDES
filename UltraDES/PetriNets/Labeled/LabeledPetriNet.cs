#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UltraDES.Systems;
using AutomatonMarking = UltraDES.Marking;
using AutomatonTransition = UltraDES.Transition;

namespace UltraDES.PetriNets;

/// <summary>
/// Represents a labelled Petri net <c>(N, l, M0, F)</c> associating each transition of an underlying
/// <see cref="PetriNet"/> with an <see cref="AbstractEvent"/> (or the silent event
/// <see cref="Epsilon.EpsilonEvent"/>), an initial finite marking <see cref="InitialMarking"/>, and an optional set
/// of final markings.
/// </summary>
/// <remarks>
/// <para>
/// Follows the discrete-event system Petri net language formulation of C. G. Cassandras and S. Lafortune,
/// <em>Introduction to Discrete Event Systems</em>, 2nd ed., Springer, 2008, §4.2–4.3:
/// </para>
/// <list type="bullet">
/// <item><description>
/// When <see cref="FinalMarkings"/> is <c>null</c>, every reachable marking is considered marked/final, yielding the
/// prefix-closed (P-type) Petri net language <c>L(N, l, M0)</c>.
/// </description></item>
/// <item><description>
/// When <see cref="FinalMarkings"/> is non-<c>null</c>, only markings belonging to <see cref="FinalMarkings"/> are
/// marked/final, yielding the marked (L-type) Petri net language <c>L_m(N, l, M0, F)</c>.
/// </description></item>
/// </list>
/// <para>
/// Transitions absent from the supplied label mapping are treated as silent (<see cref="Epsilon.EpsilonEvent"/>).
/// Because distinct enabled transitions may share the same event label, the induced discrete-event transition
/// relation (<see cref="IDiscreteEventSystem{TState}"/>) is in general nondeterministic.
/// </para>
/// </remarks>
public sealed class LabeledPetriNet : IDiscreteEventSystem<Marking>
{
    private readonly Dictionary<Transition, AbstractEvent> _labels;
    private readonly Dictionary<AbstractEvent, List<Transition>> _transitionsByEvent;
    private readonly List<Transition> _orderedTransitions;
    private readonly List<Place> _orderedPlaces;
    private readonly List<AbstractEvent> _alphabet;
    private readonly HashSet<Marking>? _finalMarkings;

    /// <summary>
    /// Initializes a new <see cref="LabeledPetriNet"/> over <paramref name="net"/> with transition labels
    /// <paramref name="labels"/>, initial marking <paramref name="initialMarking"/>, and optional final markings
    /// <paramref name="finalMarkings"/>.
    /// </summary>
    /// <param name="net">The underlying <see cref="PetriNet"/>. Must not be <c>null</c>.</param>
    /// <param name="labels">
    /// Mapping from transitions to <see cref="AbstractEvent"/> labels. Transitions of <paramref name="net"/> not
    /// present in <paramref name="labels"/> are assigned <see cref="Epsilon.EpsilonEvent"/> (silent). Must not be
    /// <c>null</c> and must not contain <c>null</c> keys or values.
    /// </param>
    /// <param name="initialMarking">
    /// The finite initial marking <c>M0</c>. Must not be <c>null</c> and must not contain <c>ω</c> (<c>null</c>).
    /// </param>
    /// <param name="finalMarkings">
    /// Optional set of finite final markings <c>F</c>. Pass <c>null</c> to mark every reachable marking
    /// (prefix-closed P-type language); pass an explicit (possibly empty) collection for an L-type language.
    /// </param>
    /// <param name="name">
    /// Optional name for this labelled Petri net. Defaults to <see cref="PetriNet.Name"/> of <paramref name="net"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="net"/>, <paramref name="labels"/>, or <paramref name="initialMarking"/> is
    /// <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="labels"/> contains a <c>null</c> key or value, when
    /// <paramref name="initialMarking"/> contains <c>ω</c>, or when <paramref name="finalMarkings"/> contains a
    /// <c>null</c> element or an <c>ω</c> marking.
    /// </exception>
    public LabeledPetriNet(
        PetriNet net,
        IReadOnlyDictionary<Transition, AbstractEvent> labels,
        Marking initialMarking,
        IEnumerable<Marking>? finalMarkings = null,
        string? name = null)
    {
        Net = net ?? throw new ArgumentNullException(nameof(net));
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        ExtendedPetriNet.ValidateFiniteMarking(initialMarking, nameof(initialMarking));

        InitialMarking = initialMarking;
        Name = name ?? net.Name ?? string.Empty;

        foreach (var kvp in labels)
        {
            if (kvp.Key is null)
                throw new ArgumentException("Labels dictionary cannot contain a null transition key.", nameof(labels));
            if (kvp.Value is null)
                throw new ArgumentException($"Label for transition '{kvp.Key}' cannot be null.", nameof(labels));
        }

        _orderedPlaces = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        _orderedTransitions = net.Transitions.OrderBy(t => t.ToString(), StringComparer.Ordinal).ToList();

        _labels = new Dictionary<Transition, AbstractEvent>(_orderedTransitions.Count);
        _transitionsByEvent = new Dictionary<AbstractEvent, List<Transition>>();
        var alphabetSet = new HashSet<AbstractEvent>();
        _alphabet = new List<AbstractEvent>();

        foreach (var t in _orderedTransitions)
        {
            var ev = labels.TryGetValue(t, out var mapped) ? mapped : Epsilon.EpsilonEvent;
            _labels[t] = ev;

            if (!_transitionsByEvent.TryGetValue(ev, out var list))
            {
                list = new List<Transition>();
                _transitionsByEvent.Add(ev, list);
            }
            list.Add(t);

            if (alphabetSet.Add(ev))
                _alphabet.Add(ev);
        }

        if (finalMarkings is not null)
        {
            _finalMarkings = new HashSet<Marking>();
            foreach (var fm in finalMarkings)
            {
                if (fm is null)
                    throw new ArgumentException("Final markings collection cannot contain null elements.", nameof(finalMarkings));
                ExtendedPetriNet.ValidateFiniteMarking(fm, nameof(finalMarkings));
                _finalMarkings.Add(fm);
            }
            FinalMarkings = _finalMarkings.ToList().AsReadOnly();
        }

        Labels = new ReadOnlyDictionary<Transition, AbstractEvent>(_labels);
        Alphabet = _alphabet.AsReadOnly();
    }

    /// <summary>
    /// Gets the underlying <see cref="PetriNet"/>.
    /// </summary>
    public PetriNet Net { get; }

    /// <summary>
    /// Gets the name of this labelled Petri net.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the initial finite marking <c>M0</c>.
    /// </summary>
    public Marking InitialMarking { get; }

    /// <summary>
    /// Gets the explicit collection of final markings, or <c>null</c> when every reachable marking is final
    /// (prefix-closed P-type language).
    /// </summary>
    public IReadOnlyCollection<Marking>? FinalMarkings { get; }

    /// <summary>
    /// Gets the read-only label assignment for every transition of <see cref="Net"/> (unlabelled transitions are
    /// mapped to <see cref="Epsilon.EpsilonEvent"/>).
    /// </summary>
    public IReadOnlyDictionary<Transition, AbstractEvent> Labels { get; }

    /// <summary>
    /// Gets the event alphabet of this labelled Petri net, consisting of all observable labels appearing on
    /// transitions of <see cref="Net"/> plus <see cref="Epsilon.EpsilonEvent"/> if any transition is silent.
    /// </summary>
    public IReadOnlyCollection<AbstractEvent> Alphabet { get; }

    /// <inheritdoc />
    IEnumerable<AbstractEvent> ITransitionRelation<Marking, AbstractEvent>.Alphabet => Alphabet;

    /// <inheritdoc />
    IEnumerable<Marking> ILabelledTransitionSystem<Marking, AbstractEvent>.InitialStates =>
        new[] { InitialMarking };

    /// <summary>
    /// Returns the event label associated with transition <paramref name="transition"/>, or
    /// <see cref="Epsilon.EpsilonEvent"/> if the transition is unlabelled.
    /// </summary>
    /// <param name="transition">The transition to query. Must not be <c>null</c>.</param>
    /// <returns>The <see cref="AbstractEvent"/> label, or <see cref="Epsilon.EpsilonEvent"/> for silent transitions.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="transition"/> is <c>null</c>.</exception>
    public AbstractEvent Label(Transition transition)
    {
        if (transition is null) throw new ArgumentNullException(nameof(transition));
        return _labels.TryGetValue(transition, out var ev) ? ev : Epsilon.EpsilonEvent;
    }

    /// <summary>
    /// Returns all transitions of <see cref="Net"/> labelled with event <paramref name="ev"/>.
    /// </summary>
    /// <param name="ev">The event to look up (including <see cref="Epsilon.EpsilonEvent"/> for silent transitions). Must not be <c>null</c>.</param>
    /// <returns>
    /// A read-only list of transitions in deterministic order labelled with <paramref name="ev"/>, or an empty list
    /// if no transition carries that label.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="ev"/> is <c>null</c>.</exception>
    public IReadOnlyList<Transition> TransitionsLabelled(AbstractEvent ev)
    {
        if (ev is null) throw new ArgumentNullException(nameof(ev));
        return _transitionsByEvent.TryGetValue(ev, out var list)
            ? list.AsReadOnly()
            : Array.Empty<Transition>();
    }

    /// <summary>
    /// Determines whether <paramref name="state"/> is a marked (final) marking.
    /// </summary>
    /// <param name="state">The finite marking to check. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <returns>
    /// <c>true</c> if <see cref="FinalMarkings"/> is <c>null</c> or contains <paramref name="state"/>; otherwise,
    /// <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="state"/> contains <c>ω</c>.</exception>
    public bool IsMarked(Marking state)
    {
        ExtendedPetriNet.ValidateFiniteMarking(state, nameof(state));
        return _finalMarkings is null || _finalMarkings.Contains(state);
    }

    /// <summary>
    /// Returns the distinct event labels of all transitions enabled at marking <paramref name="state"/>.
    /// </summary>
    /// <param name="state">The finite marking to evaluate. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <returns>The enabled event labels (including <see cref="Epsilon.EpsilonEvent"/> if a silent transition is enabled).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="state"/> contains <c>ω</c>.</exception>
    public IEnumerable<AbstractEvent> Enabled(Marking state)
    {
        ExtendedPetriNet.ValidateFiniteMarking(state, nameof(state));
        var seen = new HashSet<AbstractEvent>();
        var result = new List<AbstractEvent>();
        foreach (var t in _orderedTransitions)
        {
            if (IsTransitionEnabled(state, t))
            {
                var ev = _labels[t];
                if (seen.Add(ev))
                    result.Add(ev);
            }
        }
        return result;
    }

    /// <summary>
    /// Returns all distinct successor markings reached by firing any enabled transition labelled
    /// <paramref name="label"/> from <paramref name="state"/>.
    /// </summary>
    /// <param name="state">The finite source marking. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <param name="label">The event label to fire. Must not be <c>null</c>.</param>
    /// <returns>
    /// All distinct markings <c>M'</c> such that some transition <c>t</c> with <c>Label(t) == label</c> is enabled
    /// at <paramref name="state"/> and firing <c>t</c> yields <c>M'</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="state"/> or <paramref name="label"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="state"/> contains <c>ω</c>.</exception>
    public IEnumerable<Marking> Successors(Marking state, AbstractEvent label)
    {
        ExtendedPetriNet.ValidateFiniteMarking(state, nameof(state));
        if (label is null) throw new ArgumentNullException(nameof(label));

        if (!_transitionsByEvent.TryGetValue(label, out var candidates))
            return Array.Empty<Marking>();

        var seen = new HashSet<Marking>();
        var result = new List<Marking>();
        foreach (var t in candidates)
        {
            if (IsTransitionEnabled(state, t))
            {
                var next = Net.Fire(state, t);
                if (seen.Add(next))
                    result.Add(next);
            }
        }
        return result;
    }

    /// <summary>
    /// Converts the reachable state space of this labelled Petri net into a
    /// <see cref="NondeterministicFiniteAutomaton"/> whose states represent reachable markings and whose transitions
    /// carry the corresponding event labels (including <see cref="Epsilon.EpsilonEvent"/> for silent transitions).
    /// </summary>
    /// <param name="maxMarkings">
    /// Maximum number of distinct reachable markings allowed before throwing
    /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to <c>1_000_000</c>.
    /// </param>
    /// <returns>
    /// A <see cref="NondeterministicFiniteAutomaton"/> recognizing the same language <c>(L, L_m)</c> as this
    /// labelled Petri net.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when the reachable marking set exceeds <paramref name="maxMarkings"/> states.
    /// </exception>
    /// <remarks>
    /// Performs a breadth-first exploration of the reachability graph (Cassandras &amp; Lafortune 2008, §4.2–4.3).
    /// States are named by the marking text and created with <see cref="UltraDES.Marking.Marked"/> when
    /// <see cref="IsMarked(Marking)"/> holds.
    /// </remarks>
    public NondeterministicFiniteAutomaton ToNondeterministicFiniteAutomaton(int maxMarkings = 1_000_000)
    {
        var (initialState, edges, _, _) = ExploreReachabilityGraph(maxMarkings);
        return new NondeterministicFiniteAutomaton(edges, initialState, Name);
    }

    /// <summary>
    /// Converts the reachable state space of this labelled Petri net into a language-equivalent
    /// <see cref="DeterministicFiniteAutomaton"/>.
    /// </summary>
    /// <param name="maxMarkings">
    /// Maximum number of distinct reachable markings allowed during reachability exploration before throwing
    /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to <c>1_000_000</c>.
    /// </param>
    /// <returns>
    /// A <see cref="DeterministicFiniteAutomaton"/> whose generated and marked languages equal those of this
    /// labelled Petri net.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when the reachable marking set exceeds <paramref name="maxMarkings"/> states.
    /// </exception>
    /// <remarks>
    /// When the explored reachability graph contains no silent (<see cref="Epsilon.EpsilonEvent"/>) transitions and
    /// is deterministic (at most one successor marking per <c>(marking, event)</c> pair), the
    /// <see cref="DeterministicFiniteAutomaton"/> is constructed directly in O(|R| + |E|) time. Otherwise, the
    /// underlying <see cref="NondeterministicFiniteAutomaton"/> is determinized via subset construction with
    /// ε-closure (<see cref="NondeterministicFiniteAutomaton.Determinize"/>).
    /// </remarks>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton(int maxMarkings = 1_000_000)
    {
        var (initialState, edges, hasSilent, isNondeterministic) = ExploreReachabilityGraph(maxMarkings);

        if (!hasSilent && !isNondeterministic)
            return new DeterministicFiniteAutomaton(edges, initialState, Name);

        var nfa = new NondeterministicFiniteAutomaton(edges, initialState, Name);
        return nfa.Determinize;
    }

    private (State InitialState, List<AutomatonTransition> Edges, bool HasSilent, bool IsNondeterministic)
        ExploreReachabilityGraph(int maxMarkings)
    {
        if (maxMarkings < 1)
            throw new ArgumentOutOfRangeException(nameof(maxMarkings), "Maximum markings limit must be at least 1.");

        var stateMap = new Dictionary<Marking, State>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<Marking>();

        State GetOrCreateState(Marking m, out bool added)
        {
            if (stateMap.TryGetValue(m, out var existing))
            {
                added = false;
                return existing;
            }

            if (stateMap.Count >= maxMarkings)
                throw new StateSpaceLimitExceededException(maxMarkings);

            var alias = MakeUniqueMarkingAlias(m, usedNames);
            var markFlag = IsMarked(m) ? AutomatonMarking.Marked : AutomatonMarking.Unmarked;
            var state = new State(alias, markFlag);
            stateMap.Add(m, state);
            queue.Enqueue(m);
            added = true;
            return state;
        }

        var initialState = GetOrCreateState(InitialMarking, out _);
        var edges = new List<AutomatonTransition>();
        var seenEdges = new HashSet<(State Origin, AbstractEvent Trigger, State Destination)>();
        var detTargets = new Dictionary<(State Origin, AbstractEvent Trigger), State>();
        var hasSilent = false;
        var isNondeterministic = false;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var originState = stateMap[current];

            foreach (var t in _orderedTransitions)
            {
                if (!IsTransitionEnabled(current, t))
                    continue;

                var next = Net.Fire(current, t);
                var destState = GetOrCreateState(next, out _);
                var ev = _labels[t];

                if (ev.Equals(Epsilon.EpsilonEvent))
                    hasSilent = true;

                if (seenEdges.Add((originState, ev, destState)))
                {
                    edges.Add(new AutomatonTransition(originState, ev, destState));

                    var key = (originState, ev);
                    if (detTargets.TryGetValue(key, out var prevDest))
                    {
                        if (!prevDest.Equals(destState))
                            isNondeterministic = true;
                    }
                    else
                    {
                        detTargets.Add(key, destState);
                    }
                }
            }
        }

        return (initialState, edges, hasSilent, isNondeterministic);
    }

    private bool IsTransitionEnabled(Marking m, Transition t)
    {
        foreach (var p in Net.Inputs(t))
        {
            var w = Net.Input(p, t);
            var tokens = m[p]!.Value;
            if (tokens < w) return false;
        }
        return true;
    }

    private string MakeUniqueMarkingAlias(Marking m, HashSet<string> usedNames)
    {
        string baseName;
        if (_orderedPlaces.Count > 0)
        {
            baseName = string.Join(" | ", _orderedPlaces.Select(p => $"{p}: {m[p]!.Value}"));
        }
        else
        {
            var nonZero = m.Values
                .Where(kv => kv.val.HasValue && kv.val.Value > 0u)
                .OrderBy(kv => kv.place.ToString(), StringComparer.Ordinal)
                .Select(kv => $"{kv.place}: {kv.val!.Value}")
                .ToArray();
            baseName = nonZero.Length > 0 ? string.Join(" | ", nonZero) : "{}";
        }

        if (usedNames.Add(baseName))
            return baseName;

        var suffix = 1;
        string candidate;
        do
        {
            candidate = $"{baseName}#{suffix++}";
        } while (!usedNames.Add(candidate));

        return candidate;
    }
}
