using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltraDES.Efa;

/// <summary>
/// A bounded integer (or Boolean) variable of extended finite automata (EFAs), with an inclusive domain
/// <c>[Lower, Upper]</c>, a single initial value and an optional set of marked values.
/// </summary>
/// <remarks>
/// <para>
/// Following Sköldstam, Åkesson and Fabian, "Modeling of discrete event systems using finite automata with variables",
/// 46th IEEE Conference on Decision and Control, 2007, pp. 3387-3392, doi:10.1109/CDC.2007.4434894, variables are
/// global: any EFA of an <see cref="EfaSystem"/> may read a variable in its guards, and several EFAs may update it. A
/// global state is marked only when every variable holds one of its <see cref="MarkedValues"/> (all values when
/// <see cref="MarkedValues"/> is <c>null</c>) and every EFA is in a marked location.
/// </para>
/// <para>
/// The variable is itself an <see cref="EfaExpression"/> of kind <see cref="EfaExpressionKind.Variable"/>, so it can be
/// used directly in guards (<c>x &lt; 3</c>) and updates (<c>x.Assign(x + 1)</c>). Identity is by reference.
/// </para>
/// </remarks>
public sealed class EfaVariable : EfaExpression
{
    /// <summary>
    /// Creates a bounded integer variable.
    /// </summary>
    /// <param name="name">Unique name of the variable in its system. Must not be <c>null</c> or empty.</param>
    /// <param name="lower">Inclusive lower bound of the domain.</param>
    /// <param name="upper">Inclusive upper bound of the domain; at least <paramref name="lower"/>.</param>
    /// <param name="initialValue">The initial value, inside the domain.</param>
    /// <param name="markedValues">
    /// The values for which the variable is marked (each inside the domain), or <c>null</c> to mark every value.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty, the domain is empty, or a value lies outside it.</exception>
    public EfaVariable(string name, int lower, int upper, int initialValue, IEnumerable<int> markedValues = null)
        : this(name, lower, upper, initialValue, markedValues, false)
    {
    }

    private EfaVariable(string name, int lower, int upper, int initialValue, IEnumerable<int> markedValues, bool isBoolean)
        : base(isBoolean)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A variable needs a name.", nameof(name));
        if (upper < lower) throw new ArgumentException($"Empty domain [{lower}, {upper}] for variable '{name}'.", nameof(upper));
        if (initialValue < lower || initialValue > upper)
            throw new ArgumentException($"Initial value {initialValue} of '{name}' is outside [{lower}, {upper}].", nameof(initialValue));
        Name = name;
        Lower = lower;
        Upper = upper;
        InitialValue = initialValue;
        if (markedValues != null)
        {
            var marked = markedValues.Distinct().OrderBy(v => v).ToArray();
            foreach (var v in marked)
                if (v < lower || v > upper)
                    throw new ArgumentException($"Marked value {v} of '{name}' is outside [{lower}, {upper}].", nameof(markedValues));
            MarkedValues = marked;
        }
    }

    /// <summary>
    /// Creates a Boolean variable (domain <c>[0, 1]</c>, printed as <c>false</c>/<c>true</c>).
    /// </summary>
    /// <param name="name">Unique name of the variable.</param>
    /// <param name="initialValue">The initial value of the Boolean variable.</param>
    /// <param name="markedValues">The marked values, or <c>null</c> for both.</param>
    /// <returns>A new Boolean variable.</returns>
    /// <remarks>Boolean variables are the special case of bounded variables used by Sköldstam et al. (2007).</remarks>
    public static EfaVariable Boolean(string name, bool initialValue, IEnumerable<bool> markedValues = null) =>
        new EfaVariable(name, 0, 1, initialValue ? 1 : 0, markedValues?.Select(b => b ? 1 : 0), true);

    /// <summary>Gets the name of the variable.</summary>
    public string Name { get; }

    /// <summary>Gets the inclusive lower bound of the domain.</summary>
    public int Lower { get; }

    /// <summary>Gets the inclusive upper bound of the domain.</summary>
    public int Upper { get; }

    /// <summary>Gets the number of values in the domain.</summary>
    /// <exception cref="OverflowException">The domain contains more than <see cref="int.MaxValue"/> values.</exception>
    public int DomainSize => checked((int)((long)Upper - Lower + 1L));

    /// <summary>Gets the initial value.</summary>
    public int InitialValue { get; }

    /// <summary>Gets the sorted marked values, or <c>null</c> when every value is marked.</summary>
    public IReadOnlyList<int> MarkedValues { get; }

    /// <summary>Determines whether <paramref name="value"/> is a marked value of this variable.</summary>
    /// <param name="value">A value of the domain.</param>
    /// <returns><c>true</c> if the value is marked.</returns>
    public bool IsMarkedValue(int value) => MarkedValues == null || MarkedValues.Contains(value);

    /// <summary>Creates the update <c>this := value</c>, evaluated in the source state of the transition.</summary>
    /// <param name="value">The new value (an integer expression, or Boolean for a Boolean variable).</param>
    /// <returns>A new update.</returns>
    /// <remarks>
    /// An update whose value falls outside the domain disables the transition for the supervisor; if the event is
    /// uncontrollable and the transition belongs to a plant, the source state is bad (the CIF convention for range
    /// violations, used by both synthesis approaches).
    /// </remarks>
    public EfaUpdate Assign(EfaExpression value) => new EfaUpdate(this, value);

    /// <summary>Creates the update <c>this := this + amount</c>.</summary>
    /// <param name="amount">The increment (default 1).</param>
    /// <returns>A new update.</returns>
    public EfaUpdate Increment(int amount = 1) => new EfaUpdate(this, this + amount);

    /// <summary>Creates the update <c>this := this - amount</c>.</summary>
    /// <param name="amount">The decrement (default 1).</param>
    /// <returns>A new update.</returns>
    public EfaUpdate Decrement(int amount = 1) => new EfaUpdate(this, this - amount);

    /// <summary>Returns a description such as <c>count in [0..3] = 0</c>.</summary>
    /// <returns>The description.</returns>
    public string Describe() =>
        string.Format(CultureInfo.InvariantCulture, "{0} in [{1}..{2}] = {3}", Name, Lower, Upper, InitialValue);

    internal override string Render(int parentPrecedence) => Name;
}

/// <summary>
/// An assignment <c>Variable := Value</c> in the action of an EFA transition.
/// </summary>
/// <remarks>
/// All right-hand sides of a transition (and of synchronizing transitions of other EFAs) are evaluated in the source
/// state; variables not assigned keep their values (Sköldstam, Åkesson and Fabian, CDC 2007,
/// doi:10.1109/CDC.2007.4434894). When several synchronizing transitions assign the same variable, the joint step is
/// possible only if they assign the same value.
/// </remarks>
public sealed class EfaUpdate
{
    /// <summary>Creates an update.</summary>
    /// <param name="variable">The assigned variable.</param>
    /// <param name="value">The new value, of the same type (Boolean or integer) as the variable.</param>
    public EfaUpdate(EfaVariable variable, EfaExpression value)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
        if (value == null) throw new ArgumentNullException(nameof(value));
        if (value.IsBoolean && !variable.IsBoolean)
            throw new ArgumentException($"Cannot assign a Boolean to integer variable '{variable.Name}'.", nameof(value));
        if (!value.IsBoolean && variable.IsBoolean)
        {
            if (value.Kind != EfaExpressionKind.Constant)
                throw new ArgumentException($"Cannot assign an integer expression to Boolean variable '{variable.Name}'.", nameof(value));
            value = EfaExpression.Constant(value.Value != 0);
        }
        Value = value;
    }

    /// <summary>Gets the assigned variable.</summary>
    public EfaVariable Variable { get; }

    /// <summary>Gets the right-hand side.</summary>
    public EfaExpression Value { get; }

    /// <summary>Returns <c>Variable := Value</c>.</summary>
    /// <returns>The rendering.</returns>
    public override string ToString() => $"{Variable.Name} := {Value}";
}

/// <summary>
/// A transition of an extended finite automaton: <c>Source --Event [Guard] / Updates--&gt; Target</c>.
/// </summary>
/// <remarks>
/// The transition is enabled when the automaton is in <see cref="Source"/> and <see cref="Guard"/> holds; taking it moves
/// to <see cref="Target"/> and applies <see cref="Updates"/> (Sköldstam, Åkesson and Fabian, CDC 2007,
/// doi:10.1109/CDC.2007.4434894).
/// </remarks>
public sealed partial class EfaTransition
{
    internal EfaTransition(string source, AbstractEvent trigger, string target, EfaExpression guard, IReadOnlyList<EfaUpdate> updates)
    {
        Source = source;
        Event = trigger;
        Target = target;
        Guard = guard;
        Updates = updates;
    }

    /// <summary>Gets the source location.</summary>
    public string Source { get; }

    /// <summary>Gets the event label.</summary>
    public AbstractEvent Event { get; }

    /// <summary>Gets the target location.</summary>
    public string Target { get; }

    /// <summary>Gets the guard (<see cref="EfaExpression.True"/> when unguarded).</summary>
    public EfaExpression Guard { get; }

    /// <summary>Gets the updates (assignments) of the action.</summary>
    public IReadOnlyList<EfaUpdate> Updates { get; }

    /// <summary>Returns a rendering such as <c>idle --start [count &lt; 3] / count := count + 1--&gt; busy</c>.</summary>
    /// <returns>The rendering.</returns>
    public override string ToString()
    {
        var guard = Guard.Kind == EfaExpressionKind.Constant && Guard.Value != 0 ? "" : $" [{Guard}]";
        var updates = Updates.Count == 0 ? "" : " / " + string.Join(", ", Updates);
        return $"{Source} --{Event}{guard}{updates}--> {Target}";
    }
}

/// <summary>
/// A global state of an <see cref="EfaSystem"/>: the current location of every EFA and the value of every variable.
/// </summary>
/// <remarks>
/// States are the (location, valuation) pairs over which an EFA system is flattened into an ordinary automaton
/// (Sköldstam, Åkesson and Fabian, CDC 2007, doi:10.1109/CDC.2007.4434894) and over which the guards of a symbolic
/// supervisor are evaluated (Miremadi, Åkesson and Lennartson, WODES 2008, doi:10.1109/WODES.2008.4605944).
/// </remarks>
public sealed class EfaState
{
    private readonly IReadOnlyDictionary<ExtendedFiniteAutomaton, int> _locations;
    private readonly IReadOnlyDictionary<EfaVariable, int> _values;

    /// <summary>Creates a global state.</summary>
    /// <param name="locations">The current location (name) of each automaton.</param>
    /// <param name="values">The current integer value of each variable (0 or 1 for Boolean variables).</param>
    /// <exception cref="ArgumentException">A location name is unknown or a value lies outside its domain.</exception>
    public EfaState(IReadOnlyDictionary<ExtendedFiniteAutomaton, string> locations, IReadOnlyDictionary<EfaVariable, int> values)
    {
        if (locations == null) throw new ArgumentNullException(nameof(locations));
        if (values == null) throw new ArgumentNullException(nameof(values));
        var locs = new Dictionary<ExtendedFiniteAutomaton, int>();
        foreach (var kv in locations)
        {
            var idx = kv.Key.IndexOfLocation(kv.Value);
            if (idx < 0) throw new ArgumentException($"Unknown location '{kv.Value}' of '{kv.Key.Name}'.", nameof(locations));
            locs[kv.Key] = idx;
        }
        foreach (var kv in values)
            if (kv.Value < kv.Key.Lower || kv.Value > kv.Key.Upper)
                throw new ArgumentException($"Value {kv.Value} of '{kv.Key.Name}' is outside its domain.", nameof(values));
        _locations = locs;
        _values = new Dictionary<EfaVariable, int>(values.ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    internal EfaState(Dictionary<ExtendedFiniteAutomaton, int> locations, Dictionary<EfaVariable, int> values, bool _)
    {
        _locations = locations;
        _values = values;
    }

    /// <summary>Gets the value of <paramref name="variable"/>.</summary>
    /// <param name="variable">A variable of the system.</param>
    /// <returns>The value.</returns>
    public int this[EfaVariable variable] => _values[variable];

    /// <summary>Gets the current location name of <paramref name="automaton"/>.</summary>
    /// <param name="automaton">An automaton of the system.</param>
    /// <returns>The location name.</returns>
    public string Location(ExtendedFiniteAutomaton automaton) => automaton.Locations[_locations[automaton]];

    /// <summary>Gets the index of the current location of <paramref name="automaton"/>.</summary>
    /// <param name="automaton">An automaton of the system.</param>
    /// <returns>The location index in <see cref="ExtendedFiniteAutomaton.Locations"/>.</returns>
    public int LocationIndex(ExtendedFiniteAutomaton automaton) => _locations[automaton];

    /// <summary>Gets the automata covered by this state.</summary>
    public IEnumerable<ExtendedFiniteAutomaton> Automata => _locations.Keys;

    /// <summary>Gets the variables covered by this state.</summary>
    public IEnumerable<EfaVariable> Variables => _values.Keys;

    /// <summary>Returns a rendering such as <c>M1.idle, Buffer.b, count=2</c>.</summary>
    /// <returns>The rendering.</returns>
    public override string ToString() =>
        string.Join(", ", _locations.Select(kv => $"{kv.Key.Name}.{kv.Key.Locations[kv.Value]}")
            .Concat(_values.Select(kv => kv.Key.IsBoolean
                ? $"{kv.Key.Name}={(kv.Value != 0 ? "true" : "false")}"
                : $"{kv.Key.Name}={kv.Value.ToString(CultureInfo.InvariantCulture)}")));
}
