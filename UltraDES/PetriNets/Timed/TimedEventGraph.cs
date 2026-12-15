#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets;

/// <summary>
/// Represents the structural and timing data model of a Timed Event Graph (TEG) — an ordinary marked graph
/// equipped with an initial finite marking, non-negative place holding times, and optional non-negative transition
/// firing times.
/// </summary>
/// <remarks>
/// <para>
/// A Petri net is a valid event graph (marked graph) when every arc has weight <c>1</c> (ordinary net) and every
/// place <c>p</c> has exactly one input transition (<c>|•p| = 1</c>) and exactly one output transition
/// (<c>|p•| = 1</c>). Under this definition, exogenous input (source) transitions with no input places
/// (<c>|•t| = 0</c>, exposed in <see cref="SourceTransitions"/>) and output (sink) transitions with no output
/// places (<c>|t•| = 0</c>, exposed in <see cref="SinkTransitions"/>) are naturally supported while every place
/// maintains the strict marked-graph degree constraint.
/// </para>
/// <para>
/// <b>Relationship to max-plus linear models (data model only — no max-plus algebra is implemented here):</b>
/// Following F. Baccelli, G. Cohen, G. J. Olsder, and J.-P. Quadrat,
/// <em>Synchronization and Linearity: An Algebra for Discrete Event Systems</em>, Wiley, 1992, Chapter 2,
/// let <c>x_i(k)</c> denote the <c>k</c>-th firing epoch (dater) of transition <c>t_i</c> and <c>u_r(k)</c> the
/// <c>k</c>-th firing epoch of source transition <c>u_r</c>. Each arc
/// <c>(From, To, Via, τ, m)</c> in <see cref="Arcs"/> imposes the synchronization constraint
/// <c>x_To(k) &gt;= x_From(k - m) + FiringTime(From) + τ</c>. Taking the maximum over all incoming arcs of every
/// internal transition yields the max-plus linear recurrence
/// <c>x(k) = ⊕_{j=0}^{M} A_j ⊗ x(k - j) ⊕ B ⊗ u(k)</c> (or <c>⊕_j B_j ⊗ u(k - j)</c> when input places carry
/// initial tokens), where <c>M = MaxTokens</c>, <c>(A_j)_{i,l} = max { FiringTime(t_l) + τ(p) }</c> over all arcs
/// from <c>t_l</c> to <c>t_i</c> with <c>Tokens == j</c> (and <c>-∞</c> when no such arc exists), and
/// <c>B</c> collects the arcs from <see cref="SourceTransitions"/> to internal transitions. Similarly, output
/// matrices map internal transitions to <see cref="SinkTransitions"/>.
/// </para>
/// </remarks>
public sealed partial class TimedEventGraph
{
    private readonly Dictionary<Place, double> _holdingTimes;
    private readonly Dictionary<Transition, double> _firingTimes;
    private readonly Dictionary<Place, uint> _initialTokens;

    private TimedEventGraph(
        PetriNet net,
        string name,
        Marking initialMarking,
        IReadOnlyList<Transition> transitions,
        IReadOnlyList<Place> places,
        IReadOnlyList<TimedEventGraphArc> arcs,
        IReadOnlyList<Transition> sourceTransitions,
        IReadOnlyList<Transition> sinkTransitions,
        uint maxTokens,
        Dictionary<Place, double> holdingTimes,
        Dictionary<Transition, double> firingTimes,
        Dictionary<Place, uint> initialTokens)
    {
        Net = net;
        Name = name;
        InitialMarking = initialMarking;
        Transitions = transitions;
        Places = places;
        Arcs = arcs;
        SourceTransitions = sourceTransitions;
        SinkTransitions = sinkTransitions;
        MaxTokens = maxTokens;
        _holdingTimes = holdingTimes;
        _firingTimes = firingTimes;
        _initialTokens = initialTokens;
    }

    /// <summary>
    /// Initializes a new <see cref="TimedEventGraph"/> from an ordinary marked-graph <see cref="PetriNet"/>, a
    /// finite initial marking, place holding times, and optional transition firing times.
    /// </summary>
    /// <param name="net">
    /// The underlying <see cref="PetriNet"/>. Must be an ordinary marked graph (all arc weights equal to <c>1</c>,
    /// and every place having exactly one input transition and one output transition). Must not be <c>null</c>.
    /// </param>
    /// <param name="initialMarking">
    /// The finite initial marking <c>M0</c>. Must not be <c>null</c> and must not contain <c>ω</c> (<c>null</c>).
    /// </param>
    /// <param name="holdingTimes">
    /// Non-negative finite holding times <c>τ(p) &gt;= 0</c> per place. Places of <paramref name="net"/> absent from
    /// this dictionary default to <c>0.0</c>. Must not be <c>null</c>.
    /// </param>
    /// <param name="firingTimes">
    /// Optional non-negative finite firing times <c>d(t) &gt;= 0</c> per transition. Absent transitions (or
    /// <c>null</c>) default to <c>0.0</c>.
    /// </param>
    /// <param name="name">
    /// Optional display name. Defaults to <see cref="PetriNet.Name"/> of <paramref name="net"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="net"/>, <paramref name="initialMarking"/>, or <paramref name="holdingTimes"/> is
    /// <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="net"/> is not an ordinary marked graph, when <paramref name="initialMarking"/>
    /// contains <c>ω</c>, or when any holding time or firing time is negative, <see cref="double.NaN"/>, or
    /// infinite.
    /// </exception>
    public TimedEventGraph(
        PetriNet net,
        Marking initialMarking,
        IReadOnlyDictionary<Place, double> holdingTimes,
        IReadOnlyDictionary<Transition, double>? firingTimes = null,
        string? name = null)
    {
        if (net is null) throw new ArgumentNullException(nameof(net));
        if (initialMarking is null) throw new ArgumentNullException(nameof(initialMarking));
        if (holdingTimes is null) throw new ArgumentNullException(nameof(holdingTimes));

        if (!TryBuild(net, initialMarking, holdingTimes, firingTimes, name, out var built, out var error))
            throw new ArgumentException(error, nameof(net));

        Net = built!.Net;
        Name = built.Name;
        InitialMarking = built.InitialMarking;
        Transitions = built.Transitions;
        Places = built.Places;
        Arcs = built.Arcs;
        SourceTransitions = built.SourceTransitions;
        SinkTransitions = built.SinkTransitions;
        MaxTokens = built.MaxTokens;
        _holdingTimes = built._holdingTimes;
        _firingTimes = built._firingTimes;
        _initialTokens = built._initialTokens;
    }

    /// <summary>
    /// Gets the underlying marked-graph <see cref="PetriNet"/>.
    /// </summary>
    public PetriNet Net { get; }

    /// <summary>
    /// Gets the name of this timed event graph.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the initial finite marking <c>M0</c>.
    /// </summary>
    public Marking InitialMarking { get; }

    /// <summary>
    /// Gets the transitions of this timed event graph in deterministic ordinal order by name.
    /// </summary>
    public IReadOnlyList<Transition> Transitions { get; }

    /// <summary>
    /// Gets the places of this timed event graph in deterministic ordinal order by name.
    /// </summary>
    public IReadOnlyList<Place> Places { get; }

    /// <summary>
    /// Gets all collapsed transition-to-transition timed arcs (one per place in <see cref="Places"/>) in
    /// deterministic order.
    /// </summary>
    public IReadOnlyList<TimedEventGraphArc> Arcs { get; }

    /// <summary>
    /// Gets the exogenous input (source) transitions having no input places (<c>|•t| = 0</c>), in deterministic
    /// order.
    /// </summary>
    public IReadOnlyList<Transition> SourceTransitions { get; }

    /// <summary>
    /// Gets the output (sink) transitions having no output places (<c>|t•| = 0</c>), in deterministic order.
    /// </summary>
    public IReadOnlyList<Transition> SinkTransitions { get; }

    /// <summary>
    /// Gets the maximum initial token count <c>max_p M0(p)</c> across all places in <see cref="Places"/> (or
    /// <c>0</c> if the graph has no places).
    /// </summary>
    public uint MaxTokens { get; }

    /// <summary>
    /// Attempts to validate and construct a <see cref="TimedEventGraph"/> without throwing on validation failures.
    /// </summary>
    /// <param name="net">The candidate <see cref="PetriNet"/>.</param>
    /// <param name="initialMarking">The initial finite marking <c>M0</c>.</param>
    /// <param name="holdingTimes">Non-negative holding times per place (absent places default to <c>0.0</c>).</param>
    /// <param name="graph">
    /// When this method returns <c>true</c>, receives the constructed <see cref="TimedEventGraph"/>; otherwise,
    /// <c>null</c>.
    /// </param>
    /// <param name="error">
    /// When this method returns <c>false</c>, receives a diagnostic message explaining the validation failure;
    /// otherwise, <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if the timed event graph was created successfully; otherwise, <c>false</c>.</returns>
    public static bool TryCreate(
        PetriNet net,
        Marking initialMarking,
        IReadOnlyDictionary<Place, double> holdingTimes,
        out TimedEventGraph? graph,
        out string? error) =>
        TryCreate(net, initialMarking, holdingTimes, firingTimes: null, out graph, out error, name: null);

    /// <summary>
    /// Attempts to validate and construct a <see cref="TimedEventGraph"/> with optional transition firing times
    /// without throwing on validation failures.
    /// </summary>
    /// <param name="net">The candidate <see cref="PetriNet"/>.</param>
    /// <param name="initialMarking">The initial finite marking <c>M0</c>.</param>
    /// <param name="holdingTimes">Non-negative holding times per place (absent places default to <c>0.0</c>).</param>
    /// <param name="firingTimes">Optional non-negative firing times per transition (default <c>0.0</c>).</param>
    /// <param name="graph">
    /// When this method returns <c>true</c>, receives the constructed <see cref="TimedEventGraph"/>; otherwise,
    /// <c>null</c>.
    /// </param>
    /// <param name="error">
    /// When this method returns <c>false</c>, receives a diagnostic message explaining the validation failure;
    /// otherwise, <c>null</c>.
    /// </param>
    /// <param name="name">Optional name; defaults to <see cref="PetriNet.Name"/>.</param>
    /// <returns><c>true</c> if the timed event graph was created successfully; otherwise, <c>false</c>.</returns>
    public static bool TryCreate(
        PetriNet net,
        Marking initialMarking,
        IReadOnlyDictionary<Place, double> holdingTimes,
        IReadOnlyDictionary<Transition, double>? firingTimes,
        out TimedEventGraph? graph,
        out string? error,
        string? name = null) =>
        TryBuild(net, initialMarking, holdingTimes, firingTimes, name, out graph, out error);

    /// <summary>
    /// Returns the non-negative holding time <c>τ(place)</c> associated with <paramref name="place"/>.
    /// </summary>
    /// <param name="place">A place belonging to <see cref="Places"/>. Must not be <c>null</c>.</param>
    /// <returns>The holding time in time units (<c>&gt;= 0.0</c>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="place"/> does not belong to this graph.</exception>
    public double HoldingTime(Place place)
    {
        if (place is null) throw new ArgumentNullException(nameof(place));
        if (!_holdingTimes.TryGetValue(place, out var value))
            throw new ArgumentException($"Place '{place}' does not belong to this timed event graph.", nameof(place));
        return value;
    }

    /// <summary>
    /// Returns the non-negative firing time <c>d(transition)</c> associated with <paramref name="transition"/>.
    /// </summary>
    /// <param name="transition">A transition belonging to <see cref="Transitions"/>. Must not be <c>null</c>.</param>
    /// <returns>The firing time in time units (<c>&gt;= 0.0</c>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="transition"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="transition"/> does not belong to this graph.
    /// </exception>
    public double FiringTime(Transition transition)
    {
        if (transition is null) throw new ArgumentNullException(nameof(transition));
        if (!_firingTimes.TryGetValue(transition, out var value))
            throw new ArgumentException($"Transition '{transition}' does not belong to this timed event graph.", nameof(transition));
        return value;
    }

    /// <summary>
    /// Returns the initial token count <c>M0(place)</c> at <paramref name="place"/>.
    /// </summary>
    /// <param name="place">A place belonging to <see cref="Places"/>. Must not be <c>null</c>.</param>
    /// <returns>The finite non-negative initial token count at <paramref name="place"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="place"/> does not belong to this graph.</exception>
    public uint InitialTokens(Place place)
    {
        if (place is null) throw new ArgumentNullException(nameof(place));
        if (!_initialTokens.TryGetValue(place, out var value))
            throw new ArgumentException($"Place '{place}' does not belong to this timed event graph.", nameof(place));
        return value;
    }

    private static bool TryBuild(
        PetriNet? net,
        Marking? initialMarking,
        IReadOnlyDictionary<Place, double>? holdingTimes,
        IReadOnlyDictionary<Transition, double>? firingTimes,
        string? name,
        out TimedEventGraph? graph,
        out string? error)
    {
        graph = null;

        if (net is null)
        {
            error = "Petri net cannot be null.";
            return false;
        }

        if (initialMarking is null)
        {
            error = "Initial marking cannot be null.";
            return false;
        }

        if (holdingTimes is null)
        {
            error = "Holding times dictionary cannot be null.";
            return false;
        }

        foreach (var (place, val) in initialMarking.Values)
        {
            if (!val.HasValue)
            {
                error = $"Initial marking contains an omega value at place '{place}'; finite markings are required.";
                return false;
            }
        }

        foreach (var kvp in holdingTimes)
        {
            if (kvp.Key is null)
            {
                error = "Holding times dictionary cannot contain a null place key.";
                return false;
            }
            if (double.IsNaN(kvp.Value) || double.IsInfinity(kvp.Value) || kvp.Value < 0.0)
            {
                error = $"Holding time for place '{kvp.Key}' must be a finite non-negative number (got {kvp.Value}).";
                return false;
            }
        }

        if (firingTimes is not null)
        {
            foreach (var kvp in firingTimes)
            {
                if (kvp.Key is null)
                {
                    error = "Firing times dictionary cannot contain a null transition key.";
                    return false;
                }
                if (double.IsNaN(kvp.Value) || double.IsInfinity(kvp.Value) || kvp.Value < 0.0)
                {
                    error = $"Firing time for transition '{kvp.Key}' must be a finite non-negative number (got {kvp.Value}).";
                    return false;
                }
            }
        }

        // Validate ordinary net: every arc weight must equal 1.
        foreach (var (x, y) in net.Arcs)
        {
            var weight = net.Weight(x, y);
            if (weight != 1u)
            {
                error = $"Arc ({x} -> {y}) has weight {weight}; a timed event graph must be an ordinary Petri net (all arc weights equal to 1).";
                return false;
            }
        }

        var orderedPlaces = net.Places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        var orderedTransitions = net.Transitions.OrderBy(t => t.ToString(), StringComparer.Ordinal).ToList();

        var arcs = new List<TimedEventGraphArc>(orderedPlaces.Count);
        var placeHolding = new Dictionary<Place, double>(orderedPlaces.Count);
        var placeTokens = new Dictionary<Place, uint>(orderedPlaces.Count);
        var transitionsWithInputs = new HashSet<Transition>();
        var transitionsWithOutputs = new HashSet<Transition>();
        var maxTokens = 0u;

        foreach (var p in orderedPlaces)
        {
            var inputs = net.Inputs(p).ToList();
            var outputs = net.Outputs(p).ToList();

            if (inputs.Count != 1 || outputs.Count != 1)
            {
                error = $"Place '{p}' has {inputs.Count} input transition(s) and {outputs.Count} output transition(s); a marked graph requires exactly 1 input and 1 output transition per place.";
                return false;
            }

            var from = inputs[0];
            var to = outputs[0];
            var tau = holdingTimes.TryGetValue(p, out var h) ? h : 0.0;
            var tokens = initialMarking[p]!.Value;

            placeHolding[p] = tau;
            placeTokens[p] = tokens;
            if (tokens > maxTokens)
                maxTokens = tokens;

            transitionsWithOutputs.Add(from);
            transitionsWithInputs.Add(to);

            arcs.Add(new TimedEventGraphArc(from, to, p, tau, tokens));
        }

        arcs.Sort((a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(a.From.ToString(), b.From.ToString());
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(a.To.ToString(), b.To.ToString());
            if (cmp != 0) return cmp;
            return StringComparer.Ordinal.Compare(a.Via.ToString(), b.Via.ToString());
        });

        var transitionFiring = new Dictionary<Transition, double>(orderedTransitions.Count);
        var sources = new List<Transition>();
        var sinks = new List<Transition>();

        foreach (var t in orderedTransitions)
        {
            transitionFiring[t] = firingTimes is not null && firingTimes.TryGetValue(t, out var f) ? f : 0.0;

            if (!transitionsWithInputs.Contains(t))
                sources.Add(t);
            if (!transitionsWithOutputs.Contains(t))
                sinks.Add(t);
        }

        graph = new TimedEventGraph(
            net,
            name ?? net.Name ?? string.Empty,
            initialMarking,
            orderedTransitions.AsReadOnly(),
            orderedPlaces.AsReadOnly(),
            arcs.AsReadOnly(),
            sources.AsReadOnly(),
            sinks.AsReadOnly(),
            maxTokens,
            placeHolding,
            transitionFiring,
            placeTokens);

        error = null;
        return true;
    }
}
