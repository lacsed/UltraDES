using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.Efa;

/// <summary>
/// An extended finite automaton (EFA): a finite automaton whose transitions carry guards over bounded integer
/// variables and actions (updates) that assign them.
/// </summary>
/// <remarks>
/// <para>
/// Model of Sköldstam, Åkesson and Fabian, "Modeling of discrete event systems using finite automata with variables",
/// 46th IEEE Conference on Decision and Control, 2007, pp. 3387-3392, doi:10.1109/CDC.2007.4434894. An EFA is
/// <c>E = (Sigma, V, L, T, l0, Lm)</c> with alphabet <c>Sigma</c>, variables <c>V</c> (here <see cref="EfaVariable"/>
/// objects referenced by the transitions), locations <c>L</c>, transitions <c>T</c> labelled with an event, a guard and
/// an action, initial location <c>l0</c> and marked locations <c>Lm</c>.
/// </para>
/// <para>
/// EFAs are combined with <see cref="EfaSystem"/>, which plays the role of the synchronous composition of EFAs sharing
/// variables, assigns plant or specification roles and offers both synthesis approaches: flattening into a
/// <see cref="DeterministicFiniteAutomaton"/> (<see cref="EfaSystem.Flatten(int)"/>) and symbolic synthesis with guards
/// (<see cref="EfaSystem.SymbolicSupervisor(Symbolic.SymbolicSynthesisOptions)"/>). The automaton is a mutable builder;
/// a system reads it when an operation runs.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var start = new Event("start", Controllability.Controllable);
/// var finish = new Event("finish", Controllability.Uncontrollable);
/// var parts = new EfaVariable("parts", 0, 2, initialValue: 0);
/// var machine = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy" }, "idle", new[] { "idle" })
///     .AddTransition("idle", start, "busy")
///     .AddTransition("busy", finish, "idle", parts &lt; 2, parts.Increment());
/// </code>
/// </example>
public sealed partial class ExtendedFiniteAutomaton
{
    private readonly List<string> _locations;
    private readonly Dictionary<string, int> _locationIndex;
    private readonly HashSet<string> _marked;
    private readonly List<EfaTransition> _transitions = new List<EfaTransition>();
    private readonly List<AbstractEvent> _alphabet = new List<AbstractEvent>();
    private readonly HashSet<AbstractEvent> _alphabetSet = new HashSet<AbstractEvent>();

    /// <summary>
    /// Creates an EFA with the given locations and no transitions.
    /// </summary>
    /// <param name="name">Name of the automaton, unique in its system. Must not be <c>null</c> or empty.</param>
    /// <param name="locations">Distinct, non-empty location names.</param>
    /// <param name="initialLocation">The initial location <c>l0</c>.</param>
    /// <param name="markedLocations">The marked locations <c>Lm</c>.</param>
    /// <exception cref="ArgumentException">A name is empty or duplicated, or a location is unknown.</exception>
    public ExtendedFiniteAutomaton(string name, IEnumerable<string> locations, string initialLocation, IEnumerable<string> markedLocations)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("An automaton needs a name.", nameof(name));
        if (locations == null) throw new ArgumentNullException(nameof(locations));
        if (markedLocations == null) throw new ArgumentNullException(nameof(markedLocations));
        Name = name;
        _locations = new List<string>();
        _locationIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var l in locations)
        {
            if (string.IsNullOrEmpty(l)) throw new ArgumentException("Location names must be non-empty.", nameof(locations));
            if (_locationIndex.ContainsKey(l)) throw new ArgumentException($"Duplicate location '{l}'.", nameof(locations));
            _locationIndex[l] = _locations.Count;
            _locations.Add(l);
        }
        if (_locations.Count == 0) throw new ArgumentException("An automaton needs at least one location.", nameof(locations));
        if (initialLocation == null || !_locationIndex.ContainsKey(initialLocation))
            throw new ArgumentException($"Unknown initial location '{initialLocation}'.", nameof(initialLocation));
        InitialLocation = initialLocation;
        _marked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in markedLocations)
        {
            if (m == null || !_locationIndex.ContainsKey(m)) throw new ArgumentException($"Unknown marked location '{m}'.", nameof(markedLocations));
            _marked.Add(m);
        }
    }

    /// <summary>Gets the name of the automaton.</summary>
    public string Name { get; }

    /// <summary>Gets the locations, in declaration order (their indices are the values of <see cref="EfaExpression.LocationOf"/>).</summary>
    public IReadOnlyList<string> Locations => _locations;

    /// <summary>Gets the initial location.</summary>
    public string InitialLocation { get; }

    /// <summary>Gets the marked locations.</summary>
    public IReadOnlyCollection<string> MarkedLocations => _marked;

    /// <summary>Gets the transitions, in insertion order.</summary>
    public IReadOnlyList<EfaTransition> Transitions => _transitions;

    /// <summary>
    /// Gets the alphabet: the events of the transitions plus those added with <see cref="AddEvents"/>. In a composition
    /// an event of the alphabet occurs only when this automaton has an enabled transition for it.
    /// </summary>
    public IReadOnlyList<AbstractEvent> Alphabet => _alphabet;

    /// <summary>Determines whether <paramref name="location"/> is marked.</summary>
    /// <param name="location">A location name.</param>
    /// <returns><c>true</c> if the location is marked.</returns>
    public bool IsMarked(string location) => _marked.Contains(location);

    /// <summary>Returns the index of a location, or -1 when it does not exist.</summary>
    /// <param name="location">A location name.</param>
    /// <returns>The index in <see cref="Locations"/>, or -1.</returns>
    public int IndexOfLocation(string location) =>
        location != null && _locationIndex.TryGetValue(location, out var i) ? i : -1;

    /// <summary>
    /// Adds the transition <c>source --e [guard] / updates--&gt; target</c>.
    /// </summary>
    /// <param name="source">The source location.</param>
    /// <param name="e">The event. Must not be <c>null</c>.</param>
    /// <param name="target">The target location.</param>
    /// <param name="guard">The guard (a Boolean expression), or <c>null</c> for <see cref="EfaExpression.True"/>.</param>
    /// <param name="updates">The updates of the action; at most one per variable.</param>
    /// <returns>This automaton, for chaining.</returns>
    /// <exception cref="ArgumentException">A location is unknown, the guard is not Boolean or a variable is assigned twice.</exception>
    /// <remarks>Transitions follow Sköldstam, Åkesson and Fabian (CDC 2007, doi:10.1109/CDC.2007.4434894).</remarks>
    public ExtendedFiniteAutomaton AddTransition(string source, AbstractEvent e, string target, EfaExpression guard = null, params EfaUpdate[] updates)
    {
        if (IndexOfLocation(source) < 0) throw new ArgumentException($"Unknown location '{source}' in '{Name}'.", nameof(source));
        if (IndexOfLocation(target) < 0) throw new ArgumentException($"Unknown location '{target}' in '{Name}'.", nameof(target));
        if (e == null) throw new ArgumentNullException(nameof(e));
        guard ??= EfaExpression.True;
        if (!guard.IsBoolean) throw new ArgumentException($"The guard '{guard}' is not Boolean.", nameof(guard));
        var list = (updates ?? Array.Empty<EfaUpdate>()).ToArray();
        if (list.Any(u => u == null)) throw new ArgumentException("Null update.", nameof(updates));
        if (list.Select(u => u.Variable).Distinct().Count() != list.Length)
            throw new ArgumentException("A transition may assign each variable at most once.", nameof(updates));
        _transitions.Add(new EfaTransition(source, e, target, guard, list));
        AddToAlphabet(e);
        return this;
    }

    /// <summary>
    /// Adds the transition <c>source --e / updates--&gt; target</c> without a guard.
    /// </summary>
    /// <param name="source">The name of the source location.</param>
    /// <param name="e">The event labelling the transition.</param>
    /// <param name="target">The name of the target location.</param>
    /// <param name="updates">The variable updates performed when the transition occurs; at most one per variable.</param>
    /// <returns>This automaton, for chaining.</returns>
    public ExtendedFiniteAutomaton AddTransition(string source, AbstractEvent e, string target, params EfaUpdate[] updates) =>
        AddTransition(source, e, target, null, updates);

    /// <summary>
    /// Adds events to the alphabet without transitions, so that this automaton blocks them in a composition.
    /// </summary>
    /// <param name="events">The events to add to the alphabet of this automaton.</param>
    /// <returns>This automaton, for chaining.</returns>
    public ExtendedFiniteAutomaton AddEvents(params AbstractEvent[] events)
    {
        if (events == null) throw new ArgumentNullException(nameof(events));
        foreach (var e in events)
        {
            if (e == null) throw new ArgumentException("Null event.", nameof(events));
            AddToAlphabet(e);
        }
        return this;
    }

    /// <summary>
    /// Returns the predicate "this automaton is in <paramref name="location"/>", for guards of other EFAs and for
    /// readable supervisor guards (Miremadi, Åkesson and Lennartson, WODES 2008, doi:10.1109/WODES.2008.4605944).
    /// </summary>
    /// <param name="location">A location name.</param>
    /// <returns>The predicate.</returns>
    public EfaExpression At(string location)
    {
        var idx = IndexOfLocation(location);
        if (idx < 0) throw new ArgumentException($"Unknown location '{location}' in '{Name}'.", nameof(location));
        return EfaExpression.LocationOf(this).In(idx);
    }

    /// <summary>
    /// Returns the predicate "this automaton is in one of <paramref name="locations"/>".
    /// </summary>
    /// <param name="locations">Location names.</param>
    /// <returns>The predicate.</returns>
    public EfaExpression AtAny(params string[] locations)
    {
        if (locations == null) throw new ArgumentNullException(nameof(locations));
        return EfaExpression.LocationOf(this).In(locations.Select(l =>
        {
            var idx = IndexOfLocation(l);
            if (idx < 0) throw new ArgumentException($"Unknown location '{l}' in '{Name}'.", nameof(locations));
            return idx;
        }));
    }

    /// <summary>
    /// Flattens this single EFA, as a plant, into an ordinary automaton with one state per reachable
    /// (location, valuation) pair.
    /// </summary>
    /// <param name="maxStates">Maximum number of states.</param>
    /// <returns>The flattened automaton.</returns>
    /// <remarks>Equivalent to flattening an <see cref="EfaSystem"/> containing only this plant; see <see cref="EfaSystem.Flatten(int)"/>.</remarks>
    public DeterministicFiniteAutomaton Flatten(int maxStates = 1_000_000) =>
        new EfaSystem().AddPlant(this).Flatten(maxStates).Plant;

    /// <summary>Returns the name of the automaton.</summary>
    /// <returns><see cref="Name"/>.</returns>
    public override string ToString() => Name;

    private void AddToAlphabet(AbstractEvent e)
    {
        if (_alphabetSet.Add(e)) _alphabet.Add(e);
    }
}
