#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UltraDES.Efa;

/// <summary>
/// An immutable, value-equal configuration of an <see cref="ExtendedFiniteAutomaton"/> or an
/// <see cref="EfaSystem"/>: the current location of each automaton together with the current valuation of every
/// variable.
/// </summary>
/// <remarks>
/// <para>
/// Two <see cref="EfaConfiguration"/> instances are equal if and only if they map the exact same set of automata to
/// identical locations and the exact same set of variables to identical integer values. Hash codes are precomputed at
/// construction so configurations can be used directly as keys in hash sets and dictionaries during state-space
/// exploration.
/// </para>
/// <para>
/// For a single automaton, <see cref="ToString"/> formats as <c>"location"</c> when there are no variables and
/// <c>"location{var1=v1, var2=v2}"</c> (for example <c>"busy{count=2}"</c>) otherwise. For multiple automata, it
/// formats as <c>"A1.loc1, A2.loc2{var1=v1}"</c>.
/// </para>
/// <para>
/// Reference: M. Sköldstam, K. Åkesson and M. Fabian, "Modeling of discrete event systems using finite automata with
/// variables", 46th IEEE Conference on Decision and Control, 2007, pp. 3387-3392, doi:10.1109/CDC.2007.4434894.
/// </para>
/// </remarks>
public sealed class EfaConfiguration : IEquatable<EfaConfiguration>
{
    private readonly Dictionary<ExtendedFiniteAutomaton, string> _locations;
    private readonly Dictionary<EfaVariable, int> _values;
    private readonly Dictionary<string, int> _valuesByName;
    private readonly ExtendedFiniteAutomaton[] _orderedAutomata;
    private readonly EfaVariable[] _orderedVariables;
    private readonly int _hashCode;

    // Fast path cache when constructed by EfaTransitionSystem from a compiled valuation array.
    internal readonly EfaCompiledSystem? CompiledOwner;
    internal readonly int[]? Valuation;

    /// <summary>
    /// Creates a configuration for a single <see cref="ExtendedFiniteAutomaton"/>.
    /// </summary>
    /// <param name="automaton">The extended finite automaton. Must not be <see langword="null"/>.</param>
    /// <param name="location">The current location name of <paramref name="automaton"/>.</param>
    /// <param name="values">Optional variable valuation; values must lie within each variable's domain.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="location"/> is unknown in <paramref name="automaton"/>, a variable value lies
    /// outside its domain, or two distinct variables share the same name.
    /// </exception>
    public EfaConfiguration(
        ExtendedFiniteAutomaton automaton,
        string location,
        IReadOnlyDictionary<EfaVariable, int>? values = null)
        : this(
            new Dictionary<ExtendedFiniteAutomaton, string>
            {
                [automaton ?? throw new ArgumentNullException(nameof(automaton))] = location
            },
            values)
    {
    }

    /// <summary>
    /// Creates a configuration for one or more extended finite automata and their variable valuation.
    /// </summary>
    /// <param name="locations">The current location of each automaton. Must not be <see langword="null"/> or empty.</param>
    /// <param name="values">Optional variable valuation; values must lie within each variable's domain.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="locations"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="locations"/> is empty, a location is unknown, or a variable value lies outside its
    /// domain.
    /// </exception>
    public EfaConfiguration(
        IReadOnlyDictionary<ExtendedFiniteAutomaton, string> locations,
        IReadOnlyDictionary<EfaVariable, int>? values = null)
    {
        if (locations is null) throw new ArgumentNullException(nameof(locations));
        if (locations.Count == 0)
            throw new ArgumentException("A configuration must contain at least one automaton.", nameof(locations));

        _locations = new Dictionary<ExtendedFiniteAutomaton, string>(locations.Count);
        var orderedAut = new List<ExtendedFiniteAutomaton>(locations.Count);
        foreach (var kv in locations)
        {
            if (kv.Key is null) throw new ArgumentException("Automaton key must not be null.", nameof(locations));
            if (kv.Key.IndexOfLocation(kv.Value) < 0)
                throw new ArgumentException($"Unknown location '{kv.Value}' in automaton '{kv.Key.Name}'.", nameof(locations));
            _locations[kv.Key] = kv.Value;
            orderedAut.Add(kv.Key);
        }

        _values = new Dictionary<EfaVariable, int>(values?.Count ?? 0);
        _valuesByName = new Dictionary<string, int>(values?.Count ?? 0, StringComparer.Ordinal);
        var orderedVar = new List<EfaVariable>(values?.Count ?? 0);
        if (values is not null)
        {
            foreach (var kv in values)
            {
                if (kv.Key is null) throw new ArgumentException("Variable key must not be null.", nameof(values));
                if (kv.Value < kv.Key.Lower || kv.Value > kv.Key.Upper)
                    throw new ArgumentException(
                        $"Value {kv.Value} of variable '{kv.Key.Name}' is outside [{kv.Key.Lower}, {kv.Key.Upper}].",
                        nameof(values));
                _values[kv.Key] = kv.Value;
                if (!_valuesByName.ContainsKey(kv.Key.Name))
                    _valuesByName[kv.Key.Name] = kv.Value;
                orderedVar.Add(kv.Key);
            }
        }

        _orderedAutomata = orderedAut.ToArray();
        _orderedVariables = orderedVar.ToArray();
        _hashCode = ComputeHashCode(_locations, _values);
    }

    private EfaConfiguration(EfaCompiledSystem compiled, int[] valuation)
    {
        CompiledOwner = compiled;
        Valuation = valuation;

        _orderedAutomata = compiled.Automata;
        _orderedVariables = compiled.Variables;
        _locations = new Dictionary<ExtendedFiniteAutomaton, string>(compiled.Automata.Length);
        for (var a = 0; a < compiled.Automata.Length; a++)
            _locations[compiled.Automata[a]] = compiled.Automata[a].Locations[valuation[a]];

        _values = new Dictionary<EfaVariable, int>(compiled.Variables.Length);
        _valuesByName = new Dictionary<string, int>(compiled.Variables.Length, StringComparer.Ordinal);
        for (var v = 0; v < compiled.Variables.Length; v++)
        {
            var val = valuation[compiled.Automata.Length + v];
            var variable = compiled.Variables[v];
            _values[variable] = val;
            _valuesByName[variable.Name] = val;
        }

        _hashCode = ComputeHashCode(_locations, _values);
    }

    internal static EfaConfiguration FromValuation(EfaCompiledSystem compiled, int[] valuation) =>
        new(compiled, valuation);

    /// <summary>
    /// Gets the current location name (for a single-EFA configuration) or the pipe-delimited composite location
    /// (for a multi-EFA configuration, e.g. <c>"M1.busy|M2.idle"</c>).
    /// </summary>
    public string Location => _orderedAutomata.Length == 1
        ? _locations[_orderedAutomata[0]]
        : string.Join("|", _orderedAutomata.Select(a => $"{a.Name}.{_locations[a]}"));

    /// <summary>Gets the location of every automaton in this configuration.</summary>
    public IReadOnlyDictionary<ExtendedFiniteAutomaton, string> Locations => _locations;

    /// <summary>Gets the current valuation of every variable in this configuration.</summary>
    public IReadOnlyDictionary<EfaVariable, int> Values => _values;

    /// <summary>Gets the current value of <paramref name="variable"/>.</summary>
    /// <param name="variable">The variable to read.</param>
    /// <returns>The integer value of the variable (0 or 1 for Boolean variables).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="variable"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="variable"/> is not part of this configuration.</exception>
    public int this[EfaVariable variable]
    {
        get
        {
            if (variable is null) throw new ArgumentNullException(nameof(variable));
            return _values[variable];
        }
    }

    /// <summary>Gets the current value of the variable named <paramref name="variableName"/>.</summary>
    /// <param name="variableName">The name of the variable whose current value is read. Must not be <see langword="null"/>.</param>
    /// <returns>The integer value of the variable (0 or 1 for Boolean variables).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="variableName"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">Thrown when no variable with that name exists in this configuration.</exception>
    public int this[string variableName]
    {
        get
        {
            if (variableName is null) throw new ArgumentNullException(nameof(variableName));
            return _valuesByName[variableName];
        }
    }

    /// <summary>Gets the current location name of <paramref name="automaton"/>.</summary>
    /// <param name="automaton">An automaton covered by this configuration.</param>
    /// <returns>The location name.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="automaton"/> is not part of this configuration.</exception>
    public string LocationOf(ExtendedFiniteAutomaton automaton)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return _locations[automaton];
    }

    /// <summary>
    /// Converts this configuration into an <see cref="EfaState"/> suitable for evaluating
    /// <see cref="EfaExpression"/> guards and querying <see cref="EfaSymbolicSupervisor"/>.
    /// </summary>
    /// <returns>An equivalent <see cref="EfaState"/>.</returns>
    public EfaState ToEfaState()
    {
        var locs = new Dictionary<ExtendedFiniteAutomaton, int>(_locations.Count);
        foreach (var kv in _locations)
            locs[kv.Key] = kv.Key.IndexOfLocation(kv.Value);
        var vals = new Dictionary<EfaVariable, int>(_values);
        return new EfaState(locs, vals, true);
    }

    /// <inheritdoc />
    public bool Equals(EfaConfiguration? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || _hashCode != other._hashCode) return false;
        if (_locations.Count != other._locations.Count || _values.Count != other._values.Count) return false;

        foreach (var kv in _locations)
        {
            if (!other._locations.TryGetValue(kv.Key, out var otherLoc) ||
                !string.Equals(kv.Value, otherLoc, StringComparison.Ordinal))
                return false;
        }

        foreach (var kv in _values)
        {
            if (!other._values.TryGetValue(kv.Key, out var otherVal) || kv.Value != otherVal)
                return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EfaConfiguration other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _hashCode;

    /// <summary>Value equality comparison for two EFA configurations.</summary>
    /// <param name="left">The first configuration to compare, or <see langword="null"/>.</param>
    /// <param name="right">The second configuration to compare, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if both are <see langword="null"/>, or if both are non-null and have the same locations and variable values; otherwise, <see langword="false"/>.</returns>
    public static bool operator ==(EfaConfiguration? left, EfaConfiguration? right) =>
        ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    /// <summary>Value inequality comparison for two EFA configurations.</summary>
    /// <param name="left">The first configuration to compare, or <see langword="null"/>.</param>
    /// <param name="right">The second configuration to compare, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the two configurations are not value-equal; otherwise, <see langword="false"/>.</returns>
    public static bool operator !=(EfaConfiguration? left, EfaConfiguration? right) => !(left == right);

    /// <summary>
    /// Returns a readable rendering of this configuration, such as <c>"busy{count=2}"</c> for a single automaton or
    /// <c>"M1.busy, M2.idle{count=2}"</c> for a composed system.
    /// </summary>
    /// <returns>The formatted string.</returns>
    public override string ToString()
    {
        var sb = new StringBuilder();
        if (_orderedAutomata.Length == 1)
        {
            sb.Append(_locations[_orderedAutomata[0]]);
        }
        else
        {
            for (var i = 0; i < _orderedAutomata.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                var a = _orderedAutomata[i];
                sb.Append(a.Name).Append('.').Append(_locations[a]);
            }
        }

        if (_orderedVariables.Length > 0)
        {
            sb.Append('{');
            for (var i = 0; i < _orderedVariables.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                var v = _orderedVariables[i];
                var x = _values[v];
                sb.Append(v.Name).Append('=');
                sb.Append(v.IsBoolean
                    ? (x != 0 ? "true" : "false")
                    : x.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append('}');
        }

        return sb.ToString();
    }

    private static int ComputeHashCode(
        Dictionary<ExtendedFiniteAutomaton, string> locations,
        Dictionary<EfaVariable, int> values)
    {
        // Order-independent hash across locations and variable valuations.
        unchecked
        {
            var locHash = 0;
            foreach (var kv in locations)
                locHash += HashCode.Combine(kv.Key, StringComparer.Ordinal.GetHashCode(kv.Value));

            var valHash = 0;
            foreach (var kv in values)
                valHash += HashCode.Combine(kv.Key, kv.Value);

            return HashCode.Combine(locations.Count, values.Count, locHash, valHash);
        }
    }
}
