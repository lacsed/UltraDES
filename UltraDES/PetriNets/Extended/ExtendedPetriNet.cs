#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

/// <summary>
/// Represents a Petri net extended by composition with inhibitor arcs, reset arcs, and finite place capacities.
/// </summary>
/// <remarks>
/// <para>
/// Because <see cref="PetriNet.EnabledTransitions(Marking)"/> and <see cref="PetriNet.Fire(Marking, Transition)"/>
/// are non-virtual, <see cref="ExtendedPetriNet"/> wraps an underlying <see cref="PetriNet"/> by composition and
/// implements <see cref="IDeterministicTransitionRelation{TState, TLabel}"/> over <see cref="Marking"/> and
/// <see cref="Transition"/>.
/// </para>
/// <para>
/// A transition <c>t</c> belonging to <see cref="Transitions"/> is enabled at a finite marking <c>M</c> if and only
/// if all of the following conditions hold:
/// </para>
/// <list type="number">
/// <item><description>
/// <b>Ordinary input arcs:</b> for every ordinary input arc <c>(p, t)</c> of <see cref="BaseNet"/> with weight
/// <c>W(p, t) &gt; 0</c>, <c>M(p) &gt;= W(p, t)</c>.
/// </description></item>
/// <item><description>
/// <b>Inhibitor arcs:</b> for every <see cref="InhibitorArc"/> <c>(p, t, k)</c>, <c>M(p) &lt; k</c>
/// (T. Agerwala, "Complete model for representing the coordination of asynchronous processes", 1974).
/// </description></item>
/// <item><description>
/// <b>Strict capacity rule:</b> letting <c>M'</c> be the candidate marking obtained by applying the ordinary
/// token update <c>M(p) - W(p, t) + W(t, p)</c> followed by emptying every place <c>p</c> with a
/// <see cref="ResetArc"/> <c>(t, p)</c> (C. Dufourd, A. Finkel, and Ph. Schnoebelen, "Reset nets between
/// decidability and undecidability", ICALP 1998, LNCS 1443, pp. 103–115), <c>M'(p) &lt;= K(p)</c> holds for every
/// place <c>p</c> in <see cref="Capacities"/> (T. Murata, "Petri nets: Properties, analysis and applications",
/// <em>Proceedings of the IEEE</em>, 77(4):541–580, 1989, §II, doi:10.1109/5.24143).
/// </description></item>
/// </list>
/// <para>
/// Inhibitor and reset arcs may reference transitions that have no ordinary arcs in <see cref="BaseNet"/>;
/// <see cref="Transitions"/> is the union of transitions from <see cref="BaseNet"/>, <see cref="InhibitorArcs"/>,
/// and <see cref="ResetArcs"/>. Because inhibitor nets are Turing-complete and reset nets have undecidable
/// reachability in general, <see cref="Reachable(Marking, int)"/> performs a bounded breadth-first search and
/// throws <see cref="StateSpaceLimitExceededException"/> when the limit is exceeded. Omega (<c>null</c>) markings
/// are not supported and are rejected with <see cref="ArgumentException"/>.
/// </para>
/// </remarks>
public sealed partial class ExtendedPetriNet : IDeterministicTransitionRelation<Marking, Transition>
{
    private readonly List<Place> _places;
    private readonly List<Transition> _transitions;
    private readonly HashSet<Transition> _transitionSet;
    private readonly List<InhibitorArc> _inhibitorArcs;
    private readonly List<ResetArc> _resetArcs;
    private readonly Dictionary<Place, uint> _capacities;
    private readonly Dictionary<Transition, TransitionData> _transitionData;

    private sealed class TransitionData
    {
        public readonly (Place Place, uint Weight)[] Inputs;
        public readonly (Place Place, uint Weight)[] Outputs;
        public readonly (Place Place, uint Threshold)[] Inhibitors;
        public readonly Place[] Resets;

        public TransitionData(
            (Place Place, uint Weight)[] inputs,
            (Place Place, uint Weight)[] outputs,
            (Place Place, uint Threshold)[] inhibitors,
            Place[] resets)
        {
            Inputs = inputs;
            Outputs = outputs;
            Inhibitors = inhibitors;
            Resets = resets;
        }
    }

    /// <summary>
    /// Initializes a new <see cref="ExtendedPetriNet"/> wrapping <paramref name="baseNet"/> with optional inhibitor
    /// arcs, reset arcs, and finite place capacities.
    /// </summary>
    /// <param name="baseNet">The underlying ordinary/weighted <see cref="PetriNet"/>. Must not be <c>null</c>.</param>
    /// <param name="inhibitorArcs">
    /// Optional collection of <see cref="InhibitorArc"/> instances. May be <c>null</c> or empty; elements must not
    /// be <c>null</c>.
    /// </param>
    /// <param name="resetArcs">
    /// Optional collection of <see cref="ResetArc"/> instances. May be <c>null</c> or empty; elements must not be
    /// <c>null</c>.
    /// </param>
    /// <param name="capacities">
    /// Optional mapping from <see cref="Place"/> to its finite token capacity <c>K(p)</c>. Places absent from this
    /// dictionary have unbounded capacity. May be <c>null</c> or empty; keys must not be <c>null</c>.
    /// </param>
    /// <param name="name">
    /// Optional name for the extended net. When <c>null</c>, defaults to <see cref="PetriNet.Name"/> of
    /// <paramref name="baseNet"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="baseNet"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="inhibitorArcs"/> or <paramref name="resetArcs"/> contains a <c>null</c> element,
    /// or when <paramref name="capacities"/> contains a <c>null</c> place key.
    /// </exception>
    public ExtendedPetriNet(
        PetriNet baseNet,
        IEnumerable<InhibitorArc>? inhibitorArcs = null,
        IEnumerable<ResetArc>? resetArcs = null,
        IReadOnlyDictionary<Place, uint>? capacities = null,
        string? name = null)
    {
        BaseNet = baseNet ?? throw new ArgumentNullException(nameof(baseNet));
        Name = name ?? baseNet.Name ?? string.Empty;

        var placeSet = new HashSet<Place>(baseNet.Places);
        _transitionSet = new HashSet<Transition>(baseNet.Transitions);

        _inhibitorArcs = new List<InhibitorArc>();
        if (inhibitorArcs is not null)
        {
            foreach (var arc in inhibitorArcs)
            {
                if (arc is null)
                    throw new ArgumentException("Inhibitor arcs collection cannot contain null elements.", nameof(inhibitorArcs));
                _inhibitorArcs.Add(arc);
                placeSet.Add(arc.Place);
                _transitionSet.Add(arc.Transition);
            }
        }

        _resetArcs = new List<ResetArc>();
        if (resetArcs is not null)
        {
            foreach (var arc in resetArcs)
            {
                if (arc is null)
                    throw new ArgumentException("Reset arcs collection cannot contain null elements.", nameof(resetArcs));
                _resetArcs.Add(arc);
                placeSet.Add(arc.Place);
                _transitionSet.Add(arc.Transition);
            }
        }

        _capacities = new Dictionary<Place, uint>();
        if (capacities is not null)
        {
            foreach (var kvp in capacities)
            {
                if (kvp.Key is null)
                    throw new ArgumentException("Capacities dictionary cannot contain a null place key.", nameof(capacities));
                _capacities[kvp.Key] = kvp.Value;
                placeSet.Add(kvp.Key);
            }
        }

        _places = placeSet.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        _transitions = _transitionSet.OrderBy(t => t.ToString(), StringComparer.Ordinal).ToList();

        InhibitorArcs = _inhibitorArcs.AsReadOnly();
        ResetArcs = _resetArcs.AsReadOnly();
        Capacities = new ReadOnlyDictionary<Place, uint>(_capacities);
        Places = _places.AsReadOnly();
        Transitions = _transitions.AsReadOnly();

        var inhibitorsByTransition = new Dictionary<Transition, List<(Place, uint)>>();
        foreach (var arc in _inhibitorArcs)
        {
            if (!inhibitorsByTransition.TryGetValue(arc.Transition, out var list))
            {
                list = new List<(Place, uint)>();
                inhibitorsByTransition.Add(arc.Transition, list);
            }
            list.Add((arc.Place, arc.Threshold));
        }

        var resetsByTransition = new Dictionary<Transition, HashSet<Place>>();
        foreach (var arc in _resetArcs)
        {
            if (!resetsByTransition.TryGetValue(arc.Transition, out var set))
            {
                set = new HashSet<Place>();
                resetsByTransition.Add(arc.Transition, set);
            }
            set.Add(arc.Place);
        }

        _transitionData = new Dictionary<Transition, TransitionData>(_transitions.Count);
        foreach (var t in _transitions)
        {
            var inputs = baseNet.Inputs(t)
                .Select(p => (p, baseNet.Input(p, t)))
                .Where(x => x.Item2 > 0u)
                .ToArray();
            var outputs = baseNet.Outputs(t)
                .Select(p => (p, baseNet.Output(p, t)))
                .Where(x => x.Item2 > 0u)
                .ToArray();
            var inhibitors = inhibitorsByTransition.TryGetValue(t, out var inhList)
                ? inhList.ToArray()
                : Array.Empty<(Place, uint)>();
            var resets = resetsByTransition.TryGetValue(t, out var resSet)
                ? resSet.ToArray()
                : Array.Empty<Place>();

            _transitionData.Add(t, new TransitionData(inputs, outputs, inhibitors, resets));
        }
    }

    /// <summary>
    /// Gets the name of this extended Petri net.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the underlying ordinary/weighted <see cref="PetriNet"/>.
    /// </summary>
    public PetriNet BaseNet { get; }

    /// <summary>
    /// Gets all places appearing in <see cref="BaseNet"/>, <see cref="InhibitorArcs"/>, <see cref="ResetArcs"/>,
    /// or <see cref="Capacities"/>.
    /// </summary>
    public IReadOnlyCollection<Place> Places { get; }

    /// <summary>
    /// Gets all transitions appearing in <see cref="BaseNet"/>, <see cref="InhibitorArcs"/>, or
    /// <see cref="ResetArcs"/>.
    /// </summary>
    public IReadOnlyCollection<Transition> Transitions { get; }

    /// <summary>
    /// Gets the inhibitor arcs of this extended Petri net.
    /// </summary>
    public IReadOnlyCollection<InhibitorArc> InhibitorArcs { get; }

    /// <summary>
    /// Gets the reset arcs of this extended Petri net.
    /// </summary>
    public IReadOnlyCollection<ResetArc> ResetArcs { get; }

    /// <summary>
    /// Gets the finite place capacities <c>K(p)</c> enforced under the strict firing rule.
    /// </summary>
    public IReadOnlyDictionary<Place, uint> Capacities { get; }

    /// <inheritdoc />
    IEnumerable<Transition> ITransitionRelation<Marking, Transition>.Alphabet => Transitions;

    /// <inheritdoc />
    IEnumerable<Transition> ITransitionRelation<Marking, Transition>.Enabled(Marking state) =>
        EnabledTransitions(state);

    /// <inheritdoc />
    IEnumerable<Marking> ITransitionRelation<Marking, Transition>.Successors(Marking state, Transition label) =>
        TryFire(state, label, out var next) ? new[] { next } : Array.Empty<Marking>();

    /// <inheritdoc />
    bool IDeterministicTransitionRelation<Marking, Transition>.TryStep(
        Marking state,
        Transition label,
        [MaybeNullWhen(false)] out Marking next) =>
        TryFire(state, label, out next);

    /// <summary>
    /// Returns all transitions in <see cref="Transitions"/> that are enabled at marking <paramref name="m"/>.
    /// </summary>
    /// <param name="m">The finite marking to evaluate. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <returns>The enabled transitions in deterministic order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m"/> contains an <c>ω</c> (<c>null</c>) entry.</exception>
    public IEnumerable<Transition> EnabledTransitions(Marking m)
    {
        ValidateFiniteMarking(m, nameof(m));
        var enabled = new List<Transition>();
        foreach (var t in _transitions)
        {
            if (TryComputeNext(m, t, out _))
                enabled.Add(t);
        }
        return enabled;
    }

    /// <summary>
    /// Determines whether transition <paramref name="t"/> is enabled at marking <paramref name="m"/>.
    /// </summary>
    /// <param name="m">The finite marking to evaluate. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <param name="t">The transition to test. Must not be <c>null</c>.</param>
    /// <returns>
    /// <c>true</c> if <paramref name="t"/> belongs to <see cref="Transitions"/> and satisfies all ordinary input,
    /// inhibitor, and strict capacity enabling conditions at <paramref name="m"/>; otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/> or <paramref name="t"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m"/> contains an <c>ω</c> (<c>null</c>) entry.</exception>
    public bool IsEnabled(Marking m, Transition t)
    {
        ValidateFiniteMarking(m, nameof(m));
        if (t is null) throw new ArgumentNullException(nameof(t));
        return TryComputeNext(m, t, out _);
    }

    /// <summary>
    /// Attempts to fire transition <paramref name="t"/> from marking <paramref name="m"/> without throwing when the
    /// transition is disabled.
    /// </summary>
    /// <param name="m">The finite source marking. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <param name="t">The transition to fire. Must not be <c>null</c>.</param>
    /// <param name="next">
    /// When this method returns <c>true</c>, receives the resulting marking; otherwise, <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if <paramref name="t"/> was enabled and fired; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/> or <paramref name="t"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m"/> contains an <c>ω</c> (<c>null</c>) entry.</exception>
    public bool TryFire(Marking m, Transition t, [MaybeNullWhen(false)] out Marking next)
    {
        ValidateFiniteMarking(m, nameof(m));
        if (t is null) throw new ArgumentNullException(nameof(t));
        return TryComputeNext(m, t, out next);
    }

    /// <summary>
    /// Fires transition <paramref name="t"/> from marking <paramref name="m"/> and returns the resulting marking.
    /// </summary>
    /// <param name="m">The finite source marking. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <param name="t">The transition to fire. Must not be <c>null</c>.</param>
    /// <returns>The successor <see cref="Marking"/> obtained after ordinary updates and reset arcs.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/> or <paramref name="t"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m"/> contains an <c>ω</c> (<c>null</c>) entry.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="t"/> does not belong to <see cref="Transitions"/> or is not enabled at
    /// <paramref name="m"/>.
    /// </exception>
    public Marking Fire(Marking m, Transition t)
    {
        if (!TryFire(m, t, out var next))
            throw new InvalidOperationException($"Transition '{t}' is not enabled at marking '{m}'.");
        return next;
    }

    /// <summary>
    /// Fires a sequence of transitions in order starting from marking <paramref name="m"/>.
    /// </summary>
    /// <param name="m">The finite starting marking. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <param name="transitions">The ordered sequence of transitions to fire. Must not be <c>null</c>.</param>
    /// <returns>
    /// The resulting <see cref="Marking"/> after firing every transition in <paramref name="transitions"/>, or
    /// <paramref name="m"/> unchanged if <paramref name="transitions"/> is empty.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/>, <paramref name="transitions"/>, or any transition element is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m"/> contains an <c>ω</c> (<c>null</c>) entry.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown if any transition in <paramref name="transitions"/> is not enabled at its intermediate marking.
    /// </exception>
    public Marking Fire(Marking m, IEnumerable<Transition> transitions)
    {
        ValidateFiniteMarking(m, nameof(m));
        if (transitions is null) throw new ArgumentNullException(nameof(transitions));

        var current = m;
        foreach (var t in transitions)
            current = Fire(current, t);
        return current;
    }

    /// <summary>
    /// Enumerates all markings reachable from <paramref name="m0"/> using breadth-first search up to
    /// <paramref name="maxMarkings"/> states.
    /// </summary>
    /// <param name="m0">The finite initial marking. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
    /// <param name="maxMarkings">
    /// The maximum number of distinct reachable markings permitted before aborting. Must be at least <c>1</c>.
    /// Defaults to <c>1_000_000</c>.
    /// </param>
    /// <returns>
    /// A read-only list of all reachable markings in breadth-first discovery order, starting with
    /// <paramref name="m0"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains an <c>ω</c> (<c>null</c>) entry.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when more than <paramref name="maxMarkings"/> distinct reachable markings are discovered.
    /// </exception>
    public IReadOnlyList<Marking> Reachable(Marking m0, int maxMarkings = 1_000_000)
    {
        ValidateFiniteMarking(m0, nameof(m0));
        if (maxMarkings < 1)
            throw new ArgumentOutOfRangeException(nameof(maxMarkings), "Maximum markings limit must be at least 1.");

        var visited = new HashSet<Marking> { m0 };
        var order = new List<Marking> { m0 };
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

                    order.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        return order.AsReadOnly();
    }

    private bool TryComputeNext(Marking m, Transition t, [MaybeNullWhen(false)] out Marking next)
    {
        if (!_transitionData.TryGetValue(t, out var data))
        {
            next = null;
            return false;
        }

        // 1. Check ordinary input arcs: M(p) >= W(p, t).
        for (var i = 0; i < data.Inputs.Length; i++)
        {
            var (p, weight) = data.Inputs[i];
            var tokens = m[p]!.Value;
            if (tokens < weight)
            {
                next = null;
                return false;
            }
        }

        // 2. Check inhibitor arcs: M(p) < threshold.
        for (var i = 0; i < data.Inhibitors.Length; i++)
        {
            var (p, threshold) = data.Inhibitors[i];
            var tokens = m[p]!.Value;
            if (tokens >= threshold)
            {
                next = null;
                return false;
            }
        }

        // 3. Apply ordinary token update followed by reset arcs.
        var dic = new Dictionary<Place, uint?>();
        foreach (var (place, val) in m.Values)
            dic[place] = val;

        for (var i = 0; i < data.Inputs.Length; i++)
        {
            var (p, weight) = data.Inputs[i];
            var cur = dic.TryGetValue(p, out var v) ? v!.Value : 0u;
            dic[p] = cur - weight;
        }

        for (var i = 0; i < data.Outputs.Length; i++)
        {
            var (p, weight) = data.Outputs[i];
            var cur = dic.TryGetValue(p, out var v) ? v!.Value : 0u;
            dic[p] = checked(cur + weight);
        }

        for (var i = 0; i < data.Resets.Length; i++)
        {
            dic[data.Resets[i]] = 0u;
        }

        // 4. Enforce strict capacity rule on the resulting marking: M'(p) <= K(p).
        if (_capacities.Count > 0)
        {
            foreach (var kvp in _capacities)
            {
                var tokens = dic.TryGetValue(kvp.Key, out var v) ? v!.Value : 0u;
                if (tokens > kvp.Value)
                {
                    next = null;
                    return false;
                }
            }
        }

        next = new Marking(dic);
        return true;
    }

    internal static void ValidateFiniteMarking(Marking m, string paramName)
    {
        if (m is null) throw new ArgumentNullException(paramName);
        foreach (var (_, val) in m.Values)
        {
            if (!val.HasValue)
                throw new ArgumentException("Omega markings are not supported.", paramName);
        }
    }
}
