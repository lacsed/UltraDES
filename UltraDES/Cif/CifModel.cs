using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Numerics;

namespace UltraDES.Cif;

/// <summary>
/// Supervisory control role of an elaborated CIF automaton or invariant.
/// </summary>
public enum CifComponentKind
{
    /// <summary>Plant component describing uncontrolled physical or system dynamics.</summary>
    Plant,

    /// <summary>Requirement component specifying constraints on allowed controlled behavior.</summary>
    Requirement,

    /// <summary>
    /// Supervisor component; treated identically to <see cref="Requirement"/> during synthesis
    /// and explicit specification construction.
    /// </summary>
    Supervisor
}

/// <summary>
/// Immutable elaborated CIF event with an absolute dotted name, controllability flag, and dense model index.
/// </summary>
public sealed class CifEvent
{
    /// <summary>
    /// Gets the absolute dotted name of the event (for example, <c>"pad_N.S1.u_open_on"</c>).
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
    /// Returns the absolute dotted name of this event (<see cref="Name"/>).
    /// </summary>
    /// <returns>The value of <see cref="Name"/>.</returns>
    public override string ToString() => Name;
}

/// <summary>
/// Immutable finite-domain variable in an elaborated <see cref="CifModel"/>, representing either an automaton's
/// implicit location variable or an explicit discrete variable (<c>disc</c>).
/// </summary>
/// <remarks>
/// Every variable takes integer values in the inclusive range <c>[Lower, Upper]</c>. Boolean variables use <c>0</c>
/// (<c>false</c>) and <c>1</c> (<c>true</c>), while location and enumeration variables map their symbolic names
/// in <see cref="ValueNames"/> to contiguous integer codes starting at <see cref="Lower"/>.
/// </remarks>
public sealed class CifVariable
{
    /// <summary>
    /// Gets the absolute dotted name of the variable; for an implicit location variable, this is the absolute
    /// dotted name of the declaring automaton.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the 0-based index of this variable in <see cref="CifModel.Variables"/> and in flat valuation arrays.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// Gets a value indicating whether this variable is the implicit location variable of an automaton (<c>true</c>)
    /// or an explicit discrete variable (<c>false</c>).
    /// </summary>
    public bool IsLocationVariable { get; }

    /// <summary>
    /// Gets a value indicating whether this variable has CIF boolean type (<c>disc bool</c>), encoded as <c>0</c>
    /// (<c>false</c>) or <c>1</c> (<c>true</c>).
    /// </summary>
    public bool IsBoolean { get; }

    /// <summary>
    /// Gets the inclusive lower bound of this variable's finite integer domain.
    /// </summary>
    public int Lower { get; }

    /// <summary>
    /// Gets the inclusive upper bound of this variable's finite integer domain.
    /// </summary>
    public int Upper { get; }

    /// <summary>
    /// Gets the number of distinct values in this variable's domain, equal to <c>Upper - Lower + 1</c>.
    /// </summary>
    /// <exception cref="OverflowException">The domain contains more than <see cref="int.MaxValue"/> values.</exception>
    public int DomainSize => checked((int)((long)Upper - Lower + 1L));

    /// <summary>
    /// Gets the ordered symbolic names of the variable's values (location names for location variables, or enumeration
    /// literal names for <c>enum</c> variables), or <c>null</c> for <c>int</c> and <c>bool</c> variables.
    /// </summary>
    public IReadOnlyList<string> ValueNames { get; }

    /// <summary>
    /// Gets the absolute dotted name of the declaring automaton, or <c>null</c> if the variable is not owned by an automaton.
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
    /// Returns the absolute dotted name of this variable (<see cref="Name"/>).
    /// </summary>
    /// <returns>The value of <see cref="Name"/>.</returns>
    public override string ToString() => Name;
}

/// <summary>
/// Immutable discrete variable assignment (<c>var := expr</c>) executed when a <see cref="CifEdge"/> is taken.
/// </summary>
/// <remarks>
/// Under CIF synchronous transition semantics, every update on a synchronizing transition evaluates its right-hand-side
/// <see cref="Value"/> expression against the pre-transition valuation before any variable changes value.
/// </remarks>
public sealed class CifUpdate
{
    /// <summary>
    /// Gets the discrete variable updated by this assignment.
    /// </summary>
    public CifVariable Variable { get; }

    /// <summary>
    /// Gets the right-hand-side expression evaluated against the current-state valuation to compute the next value of
    /// <see cref="Variable"/>.
    /// </summary>
    public CifExpression Value { get; }

    internal CifUpdate(CifVariable variable, CifExpression value)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
        Value = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Formats this update in CIF assignment syntax (<c>var := expr</c>).
    /// </summary>
    /// <returns>The assignment formatted as <c>"{Variable.Name} := {Value}"</c>.</returns>
    public override string ToString() => $"{Variable.Name} := {Value}";
}

/// <summary>
/// Immutable elaborated transition edge belonging to a <see cref="CifAutomaton"/>.
/// </summary>
public sealed class CifEdge
{
    /// <summary>
    /// Gets the synchronizing event labeling this edge.
    /// </summary>
    public CifEvent Event { get; }

    /// <summary>
    /// Gets the 0-based index of the source location in <see cref="CifAutomaton.Locations"/>.
    /// </summary>
    public int Source { get; }

    /// <summary>
    /// Gets the 0-based index of the target location in <see cref="CifAutomaton.Locations"/>
    /// (equal to <see cref="Source"/> for self-loops declared without a <c>goto</c> clause).
    /// </summary>
    public int Target { get; }

    /// <summary>
    /// Gets the boolean guard predicate that must hold for this edge to be enabled (the conjunction of all
    /// <c>when</c> clauses on the edge, or <see cref="CifBoolConstant.True"/> if unguarded).
    /// </summary>
    public CifExpression Guard { get; }

    /// <summary>
    /// Gets the read-only list of discrete variable updates executed atomically when this edge is taken.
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
/// Immutable elaborated CIF automaton with a finite set of locations, local discrete variables, synchronizing alphabet,
/// monitored events, transition edges, and initial/marked predicates.
/// </summary>
/// <remarks>
/// Each automaton owns an implicit finite-domain <see cref="LocationVariable"/> whose values
/// <c>0 .. Locations.Count - 1</c> index <see cref="Locations"/>. Events in <see cref="Alphabet"/> synchronize with all
/// other automata containing those events; events also present in <see cref="Monitors"/> self-loop without changing the
/// automaton's state whenever no edge for that event is enabled.
/// </remarks>
public sealed class CifAutomaton
{
    /// <summary>
    /// Gets the absolute dotted name of the automaton.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the supervisory control kind (<see cref="CifComponentKind"/>) of the automaton.
    /// </summary>
    public CifComponentKind Kind { get; }

    /// <summary>
    /// Gets the implicit finite-domain variable tracking the active location index of this automaton.
    /// </summary>
    public CifVariable LocationVariable { get; }

    /// <summary>
    /// Gets the ordered, read-only list of location names in this automaton (an empty string denotes an unnamed single location).
    /// </summary>
    public IReadOnlyList<string> Locations { get; }

    /// <summary>
    /// Gets the read-only list of discrete variables declared inside this automaton, in declaration order.
    /// </summary>
    public IReadOnlyList<CifVariable> DiscreteVariables { get; }

    /// <summary>
    /// Gets the read-only alphabet of this automaton (its explicit <c>alphabet</c> declaration if present; otherwise
    /// the union of events appearing on <see cref="Edges"/> and in <see cref="Monitors"/>).
    /// </summary>
    public IReadOnlyList<CifEvent> Alphabet { get; }

    /// <summary>
    /// Gets the read-only list of events monitored by this automaton (events that self-loop when no edge is enabled
    /// instead of blocking synchronization).
    /// </summary>
    public IReadOnlyList<CifEvent> Monitors { get; }

    /// <summary>
    /// Gets the read-only list of all transition edges declared in this automaton.
    /// </summary>
    public IReadOnlyList<CifEdge> Edges { get; }

    /// <summary>
    /// Gets the boolean initial-state predicate constraining this automaton's <see cref="LocationVariable"/> and
    /// <see cref="DiscreteVariables"/>.
    /// </summary>
    public CifExpression InitialPredicate { get; }

    /// <summary>
    /// Gets the boolean marked-state predicate characterizing the marked states of this automaton.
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
    /// Optional per-event ownership of discrete variables, used by models built from extended finite automata
    /// (<see cref="UltraDES.Efa.EfaSystem"/>) in which several automata may update a shared variable. When <c>null</c>
    /// (every imported CIF model), an automaton owns <see cref="DiscreteVariables"/> for every event, as in CIF.
    /// </summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<CifVariable>> EventOwnedVariables { get; set; }

    /// <summary>
    /// Returns the discrete variables whose next value this automaton constrains when it takes part in the event with
    /// index <paramref name="eventIndex"/>: assigned on an edge, or kept unchanged by the frame condition otherwise.
    /// </summary>
    internal IReadOnlyList<CifVariable> GetOwnedVariables(int eventIndex)
    {
        if (EventOwnedVariables == null) return DiscreteVariables;
        return EventOwnedVariables.TryGetValue(eventIndex, out var owned) ? owned : Array.Empty<CifVariable>();
    }

    /// <summary>
    /// Returns the absolute dotted name of this automaton (<see cref="Name"/>).
    /// </summary>
    /// <returns>The value of <see cref="Name"/>.</returns>
    public override string ToString() => Name;
}

/// <summary>
/// Immutable state invariant or state-event exclusion invariant in an elaborated <see cref="CifModel"/>.
/// </summary>
/// <remarks>
/// For a state invariant (<see cref="Event"/> is <c>null</c>), <see cref="Predicate"/> must hold in every state
/// governed by <see cref="Kind"/>. For a state-event exclusion invariant (<see cref="Event"/> is non-<c>null</c>),
/// <see cref="Event"/> may only occur in states where <see cref="Predicate"/> holds; CIF <c>P disables e</c>
/// declarations are normalized during elaboration to <c>e needs not P</c>.
/// </remarks>
public sealed class CifInvariant
{
    /// <summary>
    /// Gets the supervisory control kind (<see cref="CifComponentKind"/>) of this invariant.
    /// </summary>
    public CifComponentKind Kind { get; }

    /// <summary>
    /// Gets the boolean predicate expression of this invariant.
    /// </summary>
    public CifExpression Predicate { get; }

    /// <summary>
    /// Gets the constrained event for a state-event exclusion invariant, or <c>null</c> for a state invariant.
    /// </summary>
    public CifEvent Event { get; }

    /// <summary>
    /// Gets the source location string from which this invariant was elaborated (for example, <c>"file.cif:123"</c>),
    /// or an empty string if unavailable.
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
    /// Formats this invariant in CIF syntax (<c>"{kind} invariant {Predicate};"</c> or
    /// <c>"{kind} invariant {Event.Name} needs {Predicate};"</c>).
    /// </summary>
    /// <returns>A CIF-syntax string representation of this invariant.</returns>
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
/// Immutable, flat, finite-domain representation of an elaborated Eclipse ESCET CIF specification,
/// ready for symbolic (<see cref="CifSynthesis"/>) or explicit (<see cref="CifExplicit"/>) supervisor synthesis.
/// </summary>
/// <remarks>
/// <para>
/// Instances are created by <see cref="CifImporter.FromFile(string)"/> or
/// <see cref="CifImporter.FromString(string, string, Func{string, string})"/> after expanding imports, groups, and
/// parameterized definitions into flat absolute dotted names.
/// </para>
/// <para>
/// All exposed collections are read-only and the object graph is immutable and safe for concurrent read access.
/// Name lookups (<see cref="FindAutomaton(string)"/>, <see cref="FindEvent(string)"/>, and
/// <see cref="FindVariable(string)"/>) use exact <see cref="StringComparer.Ordinal"/> matching in <c>O(1)</c>
/// expected time.
/// </para>
/// </remarks>
public sealed class CifModel
{
    private readonly Dictionary<string, CifAutomaton> _automataByName;
    private readonly Dictionary<string, CifEvent> _eventsByName;
    private readonly Dictionary<string, CifVariable> _variablesByName;

    /// <summary>
    /// Gets the read-only list of all elaborated events in order of first declaration in the import-expanded source text.
    /// </summary>
    public IReadOnlyList<CifEvent> Events { get; }

    /// <summary>
    /// Gets the read-only list of all elaborated variables (both location and discrete) in declaration order;
    /// each variable's position matches its <see cref="CifVariable.Index"/>.
    /// </summary>
    public IReadOnlyList<CifVariable> Variables { get; }

    /// <summary>
    /// Gets the read-only list of all elaborated automata in order of first declaration in the import-expanded source text.
    /// </summary>
    public IReadOnlyList<CifAutomaton> Automata { get; }

    /// <summary>
    /// Gets the read-only list of all elaborated state invariants and state-event exclusion invariants.
    /// </summary>
    public IReadOnlyList<CifInvariant> Invariants { get; }

    /// <summary>
    /// Gets the read-only list of additional component-level initialization predicates (<c>initial expr;</c>).
    /// </summary>
    public IReadOnlyList<CifExpression> AdditionalInitialPredicates { get; }

    /// <summary>
    /// Gets the read-only list of additional component-level marking predicates (<c>marked expr;</c>).
    /// </summary>
    public IReadOnlyList<CifExpression> AdditionalMarkedPredicates { get; }

    /// <summary>
    /// Gets the Cartesian product of <see cref="CifVariable.DomainSize"/> across all variables belonging to
    /// <see cref="CifComponentKind.Plant"/> automata only (or <c>1</c> if there are no plant variables).
    /// </summary>
    public BigInteger PlantStateSpaceSize { get; }

    /// <summary>
    /// Gets the Cartesian product of <see cref="CifVariable.DomainSize"/> across all variables in
    /// <see cref="Variables"/> (or <c>1</c> if <see cref="Variables"/> is empty).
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
    /// Finds an elaborated automaton by its exact absolute dotted name using ordinal string comparison.
    /// </summary>
    /// <param name="name">The absolute dotted name of the automaton, or <c>null</c>.</param>
    /// <returns>
    /// The matching <see cref="CifAutomaton"/>, or <c>null</c> if <paramref name="name"/> is <c>null</c> or not found.
    /// </returns>
    public CifAutomaton FindAutomaton(string name)
    {
        if (name == null)
            return null;
        return _automataByName.TryGetValue(name, out var result) ? result : null;
    }

    /// <summary>
    /// Finds an elaborated event by its exact absolute dotted name using ordinal string comparison.
    /// </summary>
    /// <param name="name">The absolute dotted name of the event, or <c>null</c>.</param>
    /// <returns>
    /// The matching <see cref="CifEvent"/>, or <c>null</c> if <paramref name="name"/> is <c>null</c> or not found.
    /// </returns>
    public CifEvent FindEvent(string name)
    {
        if (name == null)
            return null;
        return _eventsByName.TryGetValue(name, out var result) ? result : null;
    }

    /// <summary>
    /// Finds an elaborated variable (location or discrete) by its exact absolute dotted name using ordinal string comparison.
    /// </summary>
    /// <param name="name">The absolute dotted name of the variable, or <c>null</c>.</param>
    /// <returns>
    /// The matching <see cref="CifVariable"/>, or <c>null</c> if <paramref name="name"/> is <c>null</c> or not found.
    /// </returns>
    public CifVariable FindVariable(string name)
    {
        if (name == null)
            return null;
        return _variablesByName.TryGetValue(name, out var result) ? result : null;
    }
}
