#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UltraDES.Cif;
using UltraDES.Systems;

namespace UltraDES.Efa;

/// <summary>
/// A deterministic discrete-event transition system view over an <see cref="ExtendedFiniteAutomaton"/> or a
/// composed <see cref="EfaSystem"/> whose states are <see cref="EfaConfiguration"/> values (location(s) plus
/// variable valuation) and whose labels are <see cref="AbstractEvent"/>s.
/// </summary>
/// <remarks>
/// <para>
/// Reuses the internal compiled transition representation of <see cref="EfaSystem"/> and follows the exact guard,
/// simultaneous-update, invariant, event-condition, and marking semantics of <see cref="EfaSystem.Flatten(int)"/>
/// (Sköldstam, Åkesson and Fabian, "Modeling of discrete event systems using finite automata with variables",
/// 46th IEEE CDC, 2007, pp. 3387-3392, doi:10.1109/CDC.2007.4434894).
/// </para>
/// <para>
/// Every state of <see cref="EfaTransitionSystem"/> is a valid in-domain <see cref="EfaConfiguration"/>: transitions
/// whose updates would evaluate outside a variable's declared <c>[Lower, Upper]</c> domain, raise an evaluation error
/// (such as division by zero), or violate a state invariant are disabled (agreeing with
/// <see cref="EfaSystem.Flatten(int)"/>'s <c>Specification</c> automaton, and with
/// <see cref="ExtendedFiniteAutomaton.Flatten(int)"/> for every well-guarded EFA whose updates remain within domain).
/// </para>
/// <para>
/// Note that <see cref="ExtendedFiniteAutomaton"/> and <see cref="EfaSystem"/> are mutable builders; constructing an
/// <see cref="EfaTransitionSystem"/> captures a compiled snapshot of the automaton/system as it exists at that moment.
/// </para>
/// </remarks>
public sealed class EfaTransitionSystem :
    DeterministicTransitionSystemBase<EfaConfiguration, AbstractEvent>,
    IDiscreteEventSystem<EfaConfiguration>
{
    private readonly EfaCompiledSystem _compiled;
    private readonly int[][] _participants;
    private readonly bool _hasInitialState;
    private readonly EfaConfiguration? _initialConfiguration;

    /// <summary>
    /// Creates a transition system view of a single <see cref="ExtendedFiniteAutomaton"/>.
    /// </summary>
    /// <param name="automaton">The extended finite automaton. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="automaton"/> references unknown variables or automata.</exception>
    public EfaTransitionSystem(ExtendedFiniteAutomaton automaton)
        : this(
            new EfaSystem().AddPlant(automaton ?? throw new ArgumentNullException(nameof(automaton))),
            automaton.Name)
    {
    }

    /// <summary>
    /// Creates a transition system view of a composed <see cref="EfaSystem"/> (synchronous composition of all plants
    /// and specifications with shared variables, state invariants, event conditions and marking conditions).
    /// </summary>
    /// <param name="system">The EFA system. Must not be <see langword="null"/>.</param>
    /// <param name="name">
    /// Optional display name; defaults to the automaton name (for a single EFA) or the <c>"||"</c>-joined names of
    /// the constituent automata.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="system"/> fails validation.</exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when two automata assign a shared variable on the same event in an unsupported way.
    /// </exception>
    public EfaTransitionSystem(EfaSystem system, string? name = null)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (system.Automata.Count == 0)
            throw new ArgumentException("An EFA system must contain at least one automaton.", nameof(system));

        _compiled = system.Compile();
        Name = name ?? (_compiled.Automata.Length == 1
            ? _compiled.Automata[0].Name
            : string.Join("||", _compiled.Automata.Select(static a => a.Name)));

        _participants = new int[_compiled.Events.Length][];
        for (var e = 0; e < _compiled.Events.Length; e++)
        {
            var list = new List<int>();
            for (var a = 0; a < _compiled.AutomatonCount; a++)
            {
                if (_compiled.InAlphabet[a][e])
                    list.Add(a);
            }
            _participants[e] = list.ToArray();
        }

        var init = _compiled.InitialValuation();
        _hasInitialState = Holds(_compiled.PlantInvariants, init) && Holds(_compiled.SpecInvariants, init);
        if (_hasInitialState)
            _initialConfiguration = EfaConfiguration.FromValuation(_compiled, init);
    }

    /// <inheritdoc />
    public override string Name { get; }

    /// <summary>Gets the automata included in this transition system.</summary>
    public IReadOnlyList<ExtendedFiniteAutomaton> Automata => _compiled.Automata;

    /// <summary>Gets the variables tracked by this transition system.</summary>
    public IReadOnlyList<EfaVariable> Variables => _compiled.Variables;

    /// <inheritdoc />
    protected override bool HasInitialState => _hasInitialState;

    /// <inheritdoc />
    public override EfaConfiguration InitialState =>
        _initialConfiguration ?? throw new InvalidOperationException(
            $"The EFA system '{Name}' has no valid initial configuration because the initial state violates a state invariant.");

    /// <inheritdoc />
    public override IEnumerable<AbstractEvent> Alphabet => _compiled.Events;

    /// <inheritdoc />
    public override IEnumerable<AbstractEvent> Enabled(EfaConfiguration state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        if (!TryExtractValuation(state, out var cur)) yield break;

        for (var e = 0; e < _compiled.Events.Length; e++)
        {
            if (TryStepCore(cur, e, state, out _))
                yield return _compiled.Events[e];
        }
    }

    /// <inheritdoc />
    public override bool TryStep(
        EfaConfiguration state,
        AbstractEvent label,
        [MaybeNullWhen(false)] out EfaConfiguration next)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        if (label is null) throw new ArgumentNullException(nameof(label));

        if (!_compiled.EventIndex.TryGetValue(label, out var e) || !TryExtractValuation(state, out var cur))
        {
            next = null;
            return false;
        }

        if (!TryStepCore(cur, e, state, out var nextVal))
        {
            next = null;
            return false;
        }

        next = EfaConfiguration.FromValuation(_compiled, nextVal!);
        return true;
    }

    /// <inheritdoc />
    public override bool IsMarked(EfaConfiguration state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        if (!TryExtractValuation(state, out var val)) return false;

        for (var a = 0; a < _compiled.AutomatonCount; a++)
        {
            if (!_compiled.Automata[a].IsMarked(_compiled.Automata[a].Locations[val[a]]))
                return false;
        }

        for (var v = 0; v < _compiled.Variables.Length; v++)
        {
            if (!_compiled.Variables[v].IsMarkedValue(val[_compiled.AutomatonCount + v]))
                return false;
        }

        return Holds(_compiled.MarkingConditions, val);
    }

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> positioned at <see cref="InitialState"/>.
    /// </summary>
    /// <returns>A run positioned at the initial configuration.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the initial configuration violates a state invariant.</exception>
    public Run<EfaConfiguration, AbstractEvent> Start() => Run.From<EfaConfiguration, AbstractEvent>(this);

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> positioned at an arbitrary
    /// <paramref name="configuration"/>.
    /// </summary>
    /// <param name="configuration">The starting configuration. Must not be <see langword="null"/>.</param>
    /// <returns>A run positioned at <paramref name="configuration"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="configuration"/> is <see langword="null"/>.</exception>
    public Run<EfaConfiguration, AbstractEvent> StartAt(EfaConfiguration configuration) =>
        Run.From<EfaConfiguration, AbstractEvent>(this, configuration);

    /// <summary>Starts a lenient run at <see cref="InitialState"/> and applies <paramref name="e"/>.</summary>
    /// <param name="system">The EFA transition system whose <see cref="InitialState"/> is the starting configuration of the run. Must not be <see langword="null"/>.</param>
    /// <param name="e">The event to apply after starting the run.</param>
    /// <returns>The resulting run (stuck if <paramref name="e"/> is not enabled).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<EfaConfiguration, AbstractEvent> operator |(EfaTransitionSystem system, AbstractEvent e)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Then(e);
    }

    /// <summary>Starts a lenient run at <see cref="InitialState"/> and applies <paramref name="events"/>.</summary>
    /// <param name="system">The EFA transition system whose <see cref="InitialState"/> is the starting configuration of the run. Must not be <see langword="null"/>.</param>
    /// <param name="events">The sequence of events to apply, in order, after starting the run.</param>
    /// <returns>The resulting run (stuck at the first event that is not enabled).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<EfaConfiguration, AbstractEvent> operator |(EfaTransitionSystem system, IEnumerable<AbstractEvent> events)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Then(events);
    }

    /// <summary>Starts a strict run at <see cref="InitialState"/> and applies <paramref name="e"/>.</summary>
    /// <param name="system">The EFA transition system whose <see cref="InitialState"/> is the starting configuration of the run. Must not be <see langword="null"/>.</param>
    /// <param name="e">The event to apply after starting the run.</param>
    /// <returns>The advanced run.</returns>
    /// <exception cref="UndefinedTransitionException">Thrown when <paramref name="e"/> is not enabled at <see cref="InitialState"/>.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<EfaConfiguration, AbstractEvent> operator >>(EfaTransitionSystem system, AbstractEvent e)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Step(e);
    }

    /// <summary>Starts a strict run at <see cref="InitialState"/> and applies <paramref name="events"/>.</summary>
    /// <param name="system">The EFA transition system whose <see cref="InitialState"/> is the starting configuration of the run. Must not be <see langword="null"/>.</param>
    /// <param name="events">The sequence of events to apply, in order, after starting the run.</param>
    /// <returns>The advanced run.</returns>
    /// <exception cref="UndefinedTransitionException">Thrown when any event in the sequence is not enabled.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<EfaConfiguration, AbstractEvent> operator >>(EfaTransitionSystem system, IEnumerable<AbstractEvent> events)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Step(events);
    }

    private bool TryExtractValuation(EfaConfiguration state, out int[] val)
    {
        if (ReferenceEquals(state.CompiledOwner, _compiled) && state.Valuation is not null)
        {
            val = state.Valuation;
            return true;
        }

        val = new int[_compiled.SlotCount];
        for (var a = 0; a < _compiled.AutomatonCount; a++)
        {
            var aut = _compiled.Automata[a];
            if (!state.Locations.TryGetValue(aut, out var loc))
                return false;
            var idx = aut.IndexOfLocation(loc);
            if (idx < 0) return false;
            val[a] = idx;
        }

        for (var v = 0; v < _compiled.Variables.Length; v++)
        {
            var variable = _compiled.Variables[v];
            if (!state.Values.TryGetValue(variable, out var vVal))
                return false;
            if (vVal < variable.Lower || vVal > variable.Upper)
                return false;
            val[_compiled.AutomatonCount + v] = vVal;
        }

        return Holds(_compiled.PlantInvariants, val) && Holds(_compiled.SpecInvariants, val);
    }

    private bool TryStepCore(int[] cur, int e, EfaConfiguration sourceForError, out int[]? nextValuation)
    {
        if (!Holds(_compiled.PlantConditions[e], cur) || !Holds(_compiled.SpecConditions[e], cur))
        {
            nextValuation = null;
            return false;
        }

        var participants = _participants[e];
        if (participants.Length == 0)
        {
            nextValuation = null;
            return false;
        }

        var choices = new List<EfaCompiledSystem.Edge>[participants.Length];
        for (var i = 0; i < participants.Length; i++)
        {
            var a = participants[i];
            List<EfaCompiledSystem.Edge>? enabled = null;
            foreach (var edge in _compiled.Edges[a][e])
            {
                if (edge.Source != cur[a]) continue;
                int guardVal;
                try { guardVal = edge.Guard.Evaluate(cur); }
                catch (CifEvaluationException) { continue; }
                if (guardVal == 0) continue;
                (enabled ??= new List<EfaCompiledSystem.Edge>()).Add(edge);
            }

            if (enabled is null)
            {
                nextValuation = null;
                return false;
            }
            choices[i] = enabled;
        }

        int[]? uniqueNext = null;
        var pick = new int[participants.Length];
        var assigned = new Dictionary<int, int>();

        while (true)
        {
            var candidate = (int[])cur.Clone();
            assigned.Clear();
            var consistent = true;
            var violated = false;

            for (var i = 0; i < participants.Length && consistent; i++)
            {
                var edge = choices[i][pick[i]];
                candidate[participants[i]] = edge.Target;
                foreach (var (slot, expr) in edge.Updates)
                {
                    int value;
                    try { value = expr.Evaluate(cur); }
                    catch (CifEvaluationException) { violated = true; continue; }

                    if (assigned.TryGetValue(slot, out var other) && other != value)
                    {
                        consistent = false;
                        break;
                    }
                    assigned[slot] = value;

                    var variable = _compiled.Variables[slot - _compiled.AutomatonCount];
                    if (value < variable.Lower || value > variable.Upper)
                        violated = true;
                    else
                        candidate[slot] = value;
                }
            }

            if (consistent && !violated &&
                Holds(_compiled.PlantInvariants, candidate) &&
                Holds(_compiled.SpecInvariants, candidate))
            {
                if (uniqueNext is not null && !CifExplicit.IntArrayEqualityComparer.Instance.Equals(uniqueNext, candidate))
                {
                    throw new InvalidOperationException(
                        $"The EFA composition is nondeterministic: event '{_compiled.Events[e]}' has several successors from configuration '{sourceForError}'.");
                }
                uniqueNext = candidate;
            }

            var pos = 0;
            while (pos < pick.Length && pick[pos] == choices[pos].Count - 1)
            {
                pick[pos] = 0;
                pos++;
            }
            if (pos == pick.Length) break;
            pick[pos]++;
        }

        nextValuation = uniqueNext;
        return uniqueNext is not null;
    }

    private static bool Holds(List<CifExpression> predicates, int[] val)
    {
        for (var i = 0; i < predicates.Count; i++)
        {
            try
            {
                if (predicates[i].Evaluate(val) == 0) return false;
            }
            catch (CifEvaluationException)
            {
                return false;
            }
        }
        return true;
    }
}

partial class ExtendedFiniteAutomaton
{
    /// <summary>
    /// Creates an <see cref="EfaTransitionSystem"/> adapter viewing this extended finite automaton as a
    /// deterministic discrete-event transition system over <see cref="EfaConfiguration"/> states.
    /// </summary>
    /// <returns>A compiled <see cref="EfaTransitionSystem"/> snapshot of this automaton.</returns>
    public EfaTransitionSystem AsTransitionSystem() => new(this);

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> at this automaton's initial location and initial
    /// variable values.
    /// </summary>
    /// <returns>A run positioned at the initial <see cref="EfaConfiguration"/>.</returns>
    public Run<EfaConfiguration, AbstractEvent> Start() => AsTransitionSystem().Start();
}

partial class EfaSystem
{
    /// <summary>
    /// Creates an <see cref="EfaTransitionSystem"/> adapter viewing the synchronous composition of this
    /// <see cref="EfaSystem"/> (including shared variables, invariants, event conditions and marking conditions)
    /// as a deterministic discrete-event transition system over <see cref="EfaConfiguration"/> states.
    /// </summary>
    /// <param name="name">Optional display name for the transition system.</param>
    /// <returns>A compiled <see cref="EfaTransitionSystem"/> snapshot of this system.</returns>
    public EfaTransitionSystem AsTransitionSystem(string? name = null) => new(this, name);

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> of this composed <see cref="EfaSystem"/> at its
    /// initial configuration.
    /// </summary>
    /// <returns>A run positioned at the initial <see cref="EfaConfiguration"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the initial configuration violates a state invariant.</exception>
    public Run<EfaConfiguration, AbstractEvent> Start() => AsTransitionSystem().Start();
}
