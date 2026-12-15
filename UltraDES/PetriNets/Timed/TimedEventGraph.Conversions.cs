#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets;

public sealed partial class TimedEventGraph
{
    /// <summary>
    /// Returns the underlying marked-graph <see cref="PetriNet"/> together with the initial marking of this timed
    /// event graph, forgetting the timing data.
    /// </summary>
    /// <returns>
    /// A tuple <c>(Net, InitialMarking)</c> with <see cref="Net"/> and <see cref="InitialMarking"/>. The net is an
    /// ordinary marked graph (all arc weights <c>1</c>, one input and one output transition per place), so it can
    /// be analysed with the untimed Petri net API or wrapped again with
    /// <see cref="FromPetriNet(PetriNet, Marking, IReadOnlyDictionary{Place, double}, IReadOnlyDictionary{Transition, double}, string)"/>.
    /// </returns>
    /// <remarks>
    /// O(1): both objects are stored by this graph and returned by reference. The timing semantics (holding and
    /// firing times) of F. Baccelli, G. Cohen, G. J. Olsder and J.-P. Quadrat, <em>Synchronization and Linearity</em>,
    /// Wiley, 1992, Chapter 2, are not part of the untimed net.
    /// </remarks>
    public (PetriNet Net, Marking InitialMarking) ToPetriNet() => (Net, InitialMarking);

    /// <summary>
    /// Creates a <see cref="TimedEventGraph"/> from an ordinary marked-graph <see cref="PetriNet"/>, a finite
    /// initial marking, place holding times and optional transition firing times.
    /// </summary>
    /// <param name="net">
    /// The underlying <see cref="PetriNet"/>. Must be an ordinary marked graph (all arc weights equal to <c>1</c>,
    /// and every place having exactly one input transition and one output transition). Must not be <c>null</c>.
    /// </param>
    /// <param name="initialMarking">
    /// The finite initial marking <c>M0</c>. Must not be <c>null</c> and must not contain <c>ω</c> (<c>null</c>).
    /// </param>
    /// <param name="holdingTimes">
    /// Non-negative finite holding times <c>τ(p) &gt;= 0</c> per place. Places of <paramref name="net"/> absent
    /// from this dictionary default to <c>0.0</c>. Must not be <c>null</c>.
    /// </param>
    /// <param name="firingTimes">
    /// Optional non-negative finite firing times <c>d(t) &gt;= 0</c> per transition. Absent transitions (or
    /// <c>null</c>) default to <c>0.0</c>.
    /// </param>
    /// <param name="name">Optional display name. Defaults to <see cref="PetriNet.Name"/> of <paramref name="net"/>.</param>
    /// <returns>A new <see cref="TimedEventGraph"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="net"/>, <paramref name="initialMarking"/> or <paramref name="holdingTimes"/> is
    /// <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="net"/> is not an ordinary marked graph, when <paramref name="initialMarking"/>
    /// contains <c>ω</c>, or when any holding time or firing time is negative, <see cref="double.NaN"/> or infinite.
    /// </exception>
    /// <remarks>
    /// Static factory alias of the constructor
    /// <see cref="TimedEventGraph(PetriNet, Marking, IReadOnlyDictionary{Place, double}, IReadOnlyDictionary{Transition, double}, string)"/>
    /// with identical validation, provided for a uniform <c>X.FromY(...)</c> conversion API. Inverse of
    /// <see cref="ToPetriNet"/> up to the timing data.
    /// </remarks>
    public static TimedEventGraph FromPetriNet(
        PetriNet net,
        Marking initialMarking,
        IReadOnlyDictionary<Place, double> holdingTimes,
        IReadOnlyDictionary<Transition, double>? firingTimes = null,
        string? name = null) =>
        new TimedEventGraph(net, initialMarking, holdingTimes, firingTimes, name);

    /// <summary>
    /// Attempts to create a <see cref="TimedEventGraph"/> from a marked graph without throwing on validation
    /// failures (mirror of <see cref="TryCreate(PetriNet, Marking, IReadOnlyDictionary{Place, double}, out TimedEventGraph, out string)"/>).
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
    public static bool TryFromPetriNet(
        PetriNet net,
        Marking initialMarking,
        IReadOnlyDictionary<Place, double> holdingTimes,
        out TimedEventGraph? graph,
        out string? error) =>
        TryCreate(net, initialMarking, holdingTimes, out graph, out error);

    /// <summary>
    /// Attempts to create a <see cref="TimedEventGraph"/> from a marked graph with optional transition firing
    /// times without throwing on validation failures (mirror of
    /// <see cref="TryCreate(PetriNet, Marking, IReadOnlyDictionary{Place, double}, IReadOnlyDictionary{Transition, double}, out TimedEventGraph, out string, string)"/>).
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
    public static bool TryFromPetriNet(
        PetriNet net,
        Marking initialMarking,
        IReadOnlyDictionary<Place, double> holdingTimes,
        IReadOnlyDictionary<Transition, double>? firingTimes,
        out TimedEventGraph? graph,
        out string? error,
        string? name = null) =>
        TryCreate(net, initialMarking, holdingTimes, firingTimes, out graph, out error, name);

    /// <summary>
    /// Builds a <see cref="TimedEventGraph"/> directly from transition-to-transition timed arcs, creating one
    /// place per arc (the marked-graph representation of the arc list).
    /// </summary>
    /// <param name="arcs">
    /// The timed arcs <c>(From, To, HoldingTime, Tokens)</c>: each arc becomes a place with a single input
    /// transition <c>From</c>, a single output transition <c>To</c>, holding time <c>HoldingTime</c> and
    /// <c>Tokens</c> initial tokens. Parallel arcs between the same transition pair are allowed (they receive
    /// distinct places). Must not be <c>null</c> and must not contain <c>null</c> transitions.
    /// </param>
    /// <param name="firingTimes">
    /// Optional non-negative finite firing times <c>d(t) &gt;= 0</c> per transition. Absent transitions (or
    /// <c>null</c>) default to <c>0.0</c>.
    /// </param>
    /// <param name="name">Optional display name for the graph and its underlying net.</param>
    /// <returns>
    /// A new <see cref="TimedEventGraph"/> whose <see cref="Arcs"/> reproduce the supplied arcs (same
    /// <see cref="Transition"/> instances, holding times and token counts; the <c>Via</c> places are freshly
    /// created and named <c>"From-&gt;To"</c>, disambiguated with a <c>#suffix</c> for parallel arcs).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="arcs"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when an arc has a <c>null</c> <c>From</c> or <c>To</c> transition, or when any holding time or
    /// firing time is negative, <see cref="double.NaN"/> or infinite.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Inverse of reading <see cref="Arcs"/>: <c>FromArcs(teg.Arcs.Select(a =&gt; (a.From, a.To, a.HoldingTime,
    /// a.Tokens)))</c> round-trips the arc structure, holding times and initial tokens (place identities differ).
    /// An empty arc list yields an empty timed event graph.
    /// </para>
    /// <para>
    /// Arc semantics follow the dater model of F. Baccelli, G. Cohen, G. J. Olsder and J.-P. Quadrat,
    /// <em>Synchronization and Linearity: An Algebra for Discrete Event Systems</em>, Wiley, 1992, Chapter 2:
    /// each arc imposes <c>x_To(k) &gt;= x_From(k - Tokens) + d(From) + HoldingTime</c>.
    /// </para>
    /// </remarks>
    public static TimedEventGraph FromArcs(
        IEnumerable<(Transition From, Transition To, double HoldingTime, uint Tokens)> arcs,
        IReadOnlyDictionary<Transition, double>? firingTimes = null,
        string? name = null)
    {
        if (arcs is null) throw new ArgumentNullException(nameof(arcs));

        var petriArcs = new List<Arc>();
        var holdingTimes = new Dictionary<Place, double>();
        var initialTokens = new List<(Place place, uint val)>();
        var usedPlaceNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (from, to, holdingTime, tokens) in arcs)
        {
            if (from is null || to is null)
                throw new ArgumentException("Arc transitions cannot be null.", nameof(arcs));

            var baseName = $"{from}->{to}";
            var placeName = baseName;
            var suffix = 1;
            while (!usedPlaceNames.Add(placeName))
                placeName = $"{baseName}#{suffix++}";

            var place = new Place(placeName);
            petriArcs.Add(new Arc(from, place));
            petriArcs.Add(new Arc(place, to));
            holdingTimes[place] = holdingTime;
            initialTokens.Add((place, tokens));
        }

        var net = new PetriNet(petriArcs, name ?? string.Empty);
        var initialMarking = new Marking(initialTokens);
        return new TimedEventGraph(net, initialMarking, holdingTimes, firingTimes, name);
    }
}
