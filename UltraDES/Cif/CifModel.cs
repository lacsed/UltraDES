using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Numerics;

namespace UltraDES.Cif;

/// <summary>
/// Supervisory control role of a CIF automaton or invariant.
/// </summary>
public enum CifComponentKind
{
    /// <summary>Plant behavior (unconstrained physical/system dynamics).</summary>
    Plant,

    /// <summary>Requirement specification constraining allowed behavior.</summary>
    Requirement,

    /// <summary>Supervisor specification (treated like a requirement for synthesis state-space accounting).</summary>
    Supervisor
}

/// <summary>
/// Immutable elaborated CIF event.
/// </summary>
public sealed class CifEvent
{
    /// <summary>
    /// Gets the absolute dotted name of the event (e.g., <c>"pad_N.S1.u_open_on"</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets a value indicating whether the event is controllable (<c>true</c>) or uncontrollable (<c>false</c>).
    /// </summary>
    public bool IsControllable { get; }

    /// <summary>
    /// Gets the 0-based index of this event in <see cref="CifModel.Events"/>.
    /// </summary>
    public int Index { get; }

    internal CifEvent(string name, bool isControllable, int index)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        IsControllable = isControllable;
        Index = index;
    }

    /// <summary>
    /// Returns the absolute name of the event.
    /// </summary>
    /// <returns>The event name.</returns>
    public override string ToString() => Name;
}

/// <summary>
/// Immutable finite-domain variable in an elaborated CIF model (either an automaton's implicit location variable
/// or a discrete variable).
/// </summary>
public sealed class CifVariable
{
    /// <summary>
    /// Gets the absolute dotted name of the variable.
    /// For an implicit location variable, this is the absolute name of the declaring automaton.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the 0-based index of this variable in <see cref="CifModel.Variables"/>.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// Gets a value indicating whether this variable is the implicit location variable of an automaton.
    /// </summary>
    public bool IsLocationVariable { get; }

    /// <summary>
    /// Gets a value indicating whether this variable has CIF boolean type (<c>disc bool</c>).
    /// </summary>
    public bool IsBoolean { get; }

    /// <summary>
    /// Gets the inclusive lower bound of the variable's finite integer domain.
    /// </summary>
    public int Lower { get; }

    /// <summary>
    /// Gets the inclusive upper bound of the variable's finite integer domain.
    /// </summary>
    public int Upper { get; }

    /// <summary>
    /// Gets the number of distinct values in the variable's domain (<c>Upper - Lower + 1</c>).
    /// </summary>
    public int DomainSize => Upper - Lower + 1;

    /// <summary>
    /// Gets the symbolic names of values (location names or enum literal names), or <c>null</c> for <c>int</c> and <c>bool</c>.
    /// </summary>
    public IReadOnlyList<string> ValueNames { get; }

    /// <summary>
    /// Gets the absolute dotted name of the declaring automaton, or <c>null</c> if not owned by an automaton.
    /// </summary>
    public string AutomatonName { get; }

    /// <summary>
    /// Gets the supervisory control kind of the declaring automaton.
    /// </summary>
    public CifComponentKind Kind { get; }

    internal CifVariable(
        string name,
        int index,
        bool isLocationVariable,
        bool isBoolean,
        int lower,
        int upper,
        IReadOnlyList<string> valueNames,
        string automatonName,
        CifComponentKind kind)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Index = index;
        IsLocationVariable = isLocationVariable;
        IsBoolean = isBoolean;
        Lower = lower;
        Upper = upper;
        ValueNames = valueNames;
        AutomatonName = automatonName;
        Kind = kind;
    }

    /// <summary>
    /// Returns the absolute name of the variable.
    /// </summary>
    /// <returns>The variable name.</returns>
    public override string ToString() => Name;
}

/// <summary>
/// Immutable variable assignment executed when an edge is taken.
/// </summary>
public sealed class CifUpdate
{
    /// <summary>
    /// Gets the discrete variable updated by this assignment.
    /// </summary>
    public CifVariable Variable { get; }

    /// <summary>
    /// Gets the right-hand-side expression evaluated before applying the update.
    /// </summary>
    public CifExpression Value { get; }

    internal CifUpdate(CifVariable variable, CifExpression value)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
        Value = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Formats this update in CIF syntax.
    /// </summary>
    /// <returns>The update in <c>var := expr</c> form.</returns>
    public override string ToString() => $"{Variable.Name} := {Value}";
}

/// <summary>
/// Immutable transition edge of an elaborated CIF automaton.
/// </summary>
public sealed class CifEdge
{
    /// <summary>
    /// Gets the event labeling this edge.
    /// </summary>
    public CifEvent Event { get; }

    /// <summary>
    /// Gets the 0-based index of the source location in <see cref="CifAutomaton.Locations"/>.
    /// </summary>
    public int Source { get; }

    /// <summary>
    /// Gets the 0-based index of the target location in <see cref="CifAutomaton.Locations"/>
    /// (equal to <see cref="Source"/> for self-loops without <c>goto</c>).
    /// </summary>
    public int Target { get; }

    /// <summary>
    /// Gets the guard predicate (conjunction of all edge guards, or <see cref="CifBoolConstant.True"/> if none).
    /// </summary>
    public CifExpression Guard { get; }

    /// <summary>
    /// Gets the list of discrete variable updates executed on this edge.
    /// </summary>
    public IReadOnlyList<CifUpdate> Updates { get; }

    internal CifEdge(
        CifEvent cifEvent,
        int source,
        int target,
        CifExpression guard,
        IReadOnlyList<CifUpdate> updates)
    {
        Event = cifEvent ?? throw new ArgumentNullException(nameof(cifEvent));
        Source = source;
        Target = target;
        Guard = guard ?? throw new ArgumentNullException(nameof(guard));
        Updates = updates ?? throw new ArgumentNullException(nameof(updates));
    }
}

/// <summary>
/// Immutable elaborated CIF automaton.
/// </summary>
public sealed class CifAutomaton
{
    /// <summary>
    /// Gets the absolute dotted name of the automaton.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the supervisory control kind of the automaton.
    /// </summary>
    public CifComponentKind Kind { get; }

    /// <summary>
    /// Gets the implicit finite-domain variable tracking the active location of this automaton.
    /// </summary>
    public CifVariable LocationVariable { get; }

    /// <summary>
    /// Gets the ordered list of location names (an empty string represents a nameless single location).
    /// </summary>
    public IReadOnlyList<string> Locations { get; }

    /// <summary>
    /// Gets the discrete variables declared inside this automaton, in declaration order.
    /// </summary>
    public IReadOnlyList<CifVariable> DiscreteVariables { get; }

    /// <summary>
    /// Gets the alphabet of this automaton (explicit alphabet if declared, otherwise the events appearing on its edges
    /// together with any monitored events).
    /// </summary>
    public IReadOnlyList<CifEvent> Alphabet { get; }

    /// <summary>
    /// Gets the events monitored by this automaton (never disabled by it).
    /// </summary>
    public IReadOnlyList<CifEvent> Monitors { get; }

    /// <summary>
    /// Gets all transition edges of this automaton.
    /// </summary>
    public IReadOnlyList<CifEdge> Edges { get; }

    /// <summary>
    /// Gets the initial state predicate over this automaton's location variable and discrete variables.
    /// </summary>
    public CifExpression InitialPredicate { get; }

    /// <summary>
    /// Gets the marked state predicate over this automaton's locations.
    /// </summary>
    public CifExpression MarkedPredicate { get; }

    internal CifAutomaton(
        string name,
        CifComponentKind kind,
        CifVariable locationVariable,
        IReadOnlyList<string> locations,
        IReadOnlyList<CifVariable> discreteVariables,
        IReadOnlyList<CifEvent> alphabet,
        IReadOnlyList<CifEvent> monitors,
        IReadOnlyList<CifEdge> edges,
        CifExpression initialPredicate,
        CifExpression markedPredicate)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Kind = kind;
        LocationVariable = locationVariable ?? throw new ArgumentNullException(nameof(locationVariable));
        Locations = locations ?? throw new ArgumentNullException(nameof(locations));
        DiscreteVariables = discreteVariables ?? throw new ArgumentNullException(nameof(discreteVariables));
        Alphabet = alphabet ?? throw new ArgumentNullException(nameof(alphabet));
        Monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        Edges = edges ?? throw new ArgumentNullException(nameof(edges));
        InitialPredicate = initialPredicate ?? throw new ArgumentNullException(nameof(initialPredicate));
        MarkedPredicate = markedPredicate ?? throw new ArgumentNullException(nameof(markedPredicate));
    }

    /// <summary>
    /// Returns the absolute name of the automaton.
    /// </summary>
    /// <returns>The automaton name.</returns>
    public override string ToString() => Name;
}

/// <summary>
/// Immutable state invariant or state-event exclusion invariant in an elaborated CIF model.
/// </summary>
/// <remarks>
/// For a state invariant (<see cref="Event"/> is <c>null</c>), <see cref="Predicate"/> must always hold.
/// For a state-event invariant (<see cref="Event"/> is non-<c>null</c>), <see cref="Event"/> may only occur
/// when <see cref="Predicate"/> holds; <c>P disables e</c> is normalized to <c>e needs not P</c>.
/// </remarks>
public sealed class CifInvariant
{
    /// <summary>
    /// Gets the supervisory control kind of the invariant.
    /// </summary>
    public CifComponentKind Kind { get; }

    /// <summary>
    /// Gets the invariant boolean predicate.
    /// </summary>
    public CifExpression Predicate { get; }

    /// <summary>
    /// Gets the constrained event for a state-event invariant, or <c>null</c> for a state invariant.
    /// </summary>
    public CifEvent Event { get; }

    /// <summary>
    /// Gets the source location string (e.g., <c>"file.cif:123"</c>).
    /// </summary>
    public string Source { get; }

    internal CifInvariant(CifComponentKind kind, CifExpression predicate, CifEvent cifEvent, string source)
    {
        Kind = kind;
        Predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
        Event = cifEvent;
        Source = source ?? string.Empty;
    }

    /// <summary>
    /// Formats this invariant in CIF syntax.
    /// </summary>
    /// <returns>A string representation of the invariant.</returns>
    public override string ToString()
    {
        string kindStr = Kind switch
        {
            CifComponentKind.Plant => "plant",
            CifComponentKind.Requirement => "requirement",
            CifComponentKind.Supervisor => "supervisor",
            _ => "requirement"
        };
        return Event == null
            ? $"{kindStr} invariant {Predicate};"
            : $"{kindStr} invariant {Event.Name} needs {Predicate};";
    }
}

/// <summary>
/// Immutable flat, finite-domain representation of an elaborated CIF specification,
/// suitable for symbolic (BDD) supervisor synthesis.
/// </summary>
public sealed class CifModel
{
    private readonly Dictionary<string, CifAutomaton> _automataByName;
    private readonly Dictionary<string, CifEvent> _eventsByName;
    private readonly Dictionary<string, CifVariable> _variablesByName;

    /// <summary>
    /// Gets all elaborated events in order of first declaration in the import-expanded source text.
    /// </summary>
    public IReadOnlyList<CifEvent> Events { get; }

    /// <summary>
    /// Gets all elaborated variables (location and discrete) in declaration order.
    /// </summary>
    public IReadOnlyList<CifVariable> Variables { get; }

    /// <summary>
    /// Gets all elaborated automata in order of first declaration in the import-expanded source text.
    /// </summary>
    public IReadOnlyList<CifAutomaton> Automata { get; }

    /// <summary>
    /// Gets all elaborated state and state-event invariants.
    /// </summary>
    public IReadOnlyList<CifInvariant> Invariants { get; }

    /// <summary>
    /// Gets additional component-level initialization predicates (<c>initial expr;</c>).
    /// </summary>
    public IReadOnlyList<CifExpression> AdditionalInitialPredicates { get; }

    /// <summary>
    /// Gets additional component-level marking predicates (<c>marked expr;</c>).
    /// </summary>
    public IReadOnlyList<CifExpression> AdditionalMarkedPredicates { get; }

    /// <summary>
    /// Gets the product of the domain sizes of all variables (location and discrete) belonging to
    /// <see cref="CifComponentKind.Plant"/> automata only.
    /// </summary>
    public BigInteger PlantStateSpaceSize { get; }

    /// <summary>
    /// Gets the product of the domain sizes of all variables across all automata in the model.
    /// </summary>
    public BigInteger StateSpaceSize { get; }

    internal CifModel(
        IList<CifEvent> events,
        IList<CifVariable> variables,
        IList<CifAutomaton> automata,
        IList<CifInvariant> invariants,
        IList<CifExpression> additionalInitialPredicates,
        IList<CifExpression> additionalMarkedPredicates)
    {
        Events = new ReadOnlyCollection<CifEvent>(events);
        Variables = new ReadOnlyCollection<CifVariable>(variables);
        Automata = new ReadOnlyCollection<CifAutomaton>(automata);
        Invariants = new ReadOnlyCollection<CifInvariant>(invariants);
        AdditionalInitialPredicates = new ReadOnlyCollection<CifExpression>(additionalInitialPredicates);
        AdditionalMarkedPredicates = new ReadOnlyCollection<CifExpression>(additionalMarkedPredicates);

        _eventsByName = new Dictionary<string, CifEvent>(events.Count, StringComparer.Ordinal);
        foreach (var e in events)
            _eventsByName[e.Name] = e;

        _variablesByName = new Dictionary<string, CifVariable>(variables.Count, StringComparer.Ordinal);
        BigInteger plantSize = BigInteger.One;
        BigInteger totalSize = BigInteger.One;
        foreach (var v in variables)
        {
            _variablesByName[v.Name] = v;
            BigInteger dom = v.DomainSize;
            totalSize *= dom;
            if (v.Kind == CifComponentKind.Plant)
                plantSize *= dom;
        }

        PlantStateSpaceSize = plantSize;
        StateSpaceSize = totalSize;

        _automataByName = new Dictionary<string, CifAutomaton>(automata.Count, StringComparer.Ordinal);
        foreach (var a in automata)
            _automataByName[a.Name] = a;
    }

    /// <summary>
    /// Finds an automaton by its absolute dotted name.
    /// </summary>
    /// <param name="name">The absolute dotted name of the automaton.</param>
    /// <returns>The matching <see cref="CifAutomaton"/>, or <c>null</c> if not found.</returns>
    public CifAutomaton FindAutomaton(string name)
    {
        if (name == null)
            return null;
        return _automataByName.TryGetValue(name, out var result) ? result : null;
    }

    /// <summary>
    /// Finds an event by its absolute dotted name.
    /// </summary>
    /// <param name="name">The absolute dotted name of the event.</param>
    /// <returns>The matching <see cref="CifEvent"/>, or <c>null</c> if not found.</returns>
    public CifEvent FindEvent(string name)
    {
        if (name == null)
            return null;
        return _eventsByName.TryGetValue(name, out var result) ? result : null;
    }

    /// <summary>
    /// Finds a variable by its absolute dotted name.
    /// </summary>
    /// <param name="name">The absolute dotted name of the variable.</param>
    /// <returns>The matching <see cref="CifVariable"/>, or <c>null</c> if not found.</returns>
    public CifVariable FindVariable(string name)
    {
        if (name == null)
            return null;
        return _variablesByName.TryGetValue(name, out var result) ? result : null;
    }
}
