#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.Systems;

/// <summary>
/// Internal persistent singly-linked list node for O(1) immutable trace appends in
/// <see cref="Run{TState, TLabel}"/> and <see cref="SetRun{TState, TLabel}"/>.
/// </summary>
internal sealed class SystemsTraceNode<TLabel>
{
    public readonly TLabel Label;
    public readonly SystemsTraceNode<TLabel>? Previous;
    public readonly int Count;
    private SystemsReadOnlyTrace<TLabel>? _cachedList;

    private SystemsTraceNode(TLabel label, SystemsTraceNode<TLabel>? previous)
    {
        Label = label;
        Previous = previous;
        Count = (previous?.Count ?? 0) + 1;
    }

    public static SystemsTraceNode<TLabel> Append(SystemsTraceNode<TLabel>? tail, TLabel label) =>
        new(label, tail);

    public IReadOnlyList<TLabel> AsReadOnlyList()
    {
        var cached = _cachedList;
        if (cached is not null) return cached;

        var array = new TLabel[Count];
        var node = this;
        for (var i = Count - 1; i >= 0; i--)
        {
            array[i] = node!.Label;
            node = node.Previous;
        }

        cached = new SystemsReadOnlyTrace<TLabel>(array);
        _cachedList = cached;
        return cached;
    }

    public static bool SequenceEqual(SystemsTraceNode<TLabel>? a, SystemsTraceNode<TLabel>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;

        var cmp = EqualityComparer<TLabel>.Default;
        var na = a;
        var nb = b;
        while (na is not null && nb is not null)
        {
            if (ReferenceEquals(na, nb)) return true;
            if (!cmp.Equals(na.Label, nb.Label)) return false;
            na = na.Previous;
            nb = nb.Previous;
        }

        return true;
    }

    public static int ComputeHashCode(SystemsTraceNode<TLabel>? tail)
    {
        if (tail is null) return 0;

        var list = tail.AsReadOnlyList();
        var hc = new HashCode();
        hc.Add(list.Count);
        for (var i = 0; i < list.Count; i++)
            hc.Add(list[i]);
        return hc.ToHashCode();
    }
}

/// <summary>
/// Internal immutable wrapper over an array exposing <see cref="IReadOnlyList{T}"/> without allowing mutation via cast.
/// </summary>
internal sealed class SystemsReadOnlyTrace<T> : IReadOnlyList<T>
{
    private readonly T[] _items;

    public SystemsReadOnlyTrace(T[] items) => _items = items;

    public T this[int index] => _items[index];

    public int Count => _items.Length;

    public IEnumerator<T> GetEnumerator()
    {
        for (var i = 0; i < _items.Length; i++)
            yield return _items[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Represents an immutable, value-equal execution trace through a deterministic transition relation
/// (<see cref="IDeterministicTransitionRelation{TState, TLabel}"/>).
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The transition label type.</typeparam>
/// <remarks>
/// <para>
/// Supports both lenient and strict stepping:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Lenient</b> (<see cref="Then(TLabel)"/> and the <c>|</c> operator): an undefined transition moves the run
/// into a "stuck" state (<see cref="IsDefined"/> is <see langword="false"/>, <see cref="HasFailed"/> is
/// <see langword="true"/>, and <see cref="FailedLabel"/> records the first failing label). Further lenient steps
/// are idempotent and preserve the first failure.
/// </description></item>
/// <item><description>
/// <b>Strict</b> (<see cref="Step(TLabel)"/> and the <c>&gt;&gt;</c> operator): an undefined transition throws
/// <see cref="UndefinedTransitionException"/> carrying the current state and the failing label.
/// </description></item>
/// </list>
/// <para>
/// Appending a step takes O(1) time and space via an internal persistent linked trace; <see cref="Trace"/> is
/// materialized on demand and cached. There is intentionally no implicit conversion to <typeparamref name="TState"/>;
/// read <see cref="State"/> or use deconstruction / pattern matching (<c>run is { IsDefined: true, IsMarked: true }</c>).
/// </para>
/// </remarks>
public readonly struct Run<TState, TLabel> : IEquatable<Run<TState, TLabel>>
    where TState : notnull
    where TLabel : notnull
{
    private readonly IDeterministicTransitionRelation<TState, TLabel>? _relation;
    private readonly Func<TState, bool>? _isMarked;
    private readonly TState _state;
    private readonly SystemsTraceNode<TLabel>? _traceTail;
    private readonly bool _isDefined;
    private readonly bool _hasFailed;
    private readonly TLabel? _failedLabel;

    internal Run(
        IDeterministicTransitionRelation<TState, TLabel> relation,
        Func<TState, bool>? isMarked,
        TState state,
        SystemsTraceNode<TLabel>? traceTail,
        bool isDefined,
        bool hasFailed,
        TLabel? failedLabel)
    {
        _relation = relation;
        _isMarked = isMarked;
        _state = state;
        _traceTail = traceTail;
        _isDefined = isDefined;
        _hasFailed = hasFailed;
        _failedLabel = failedLabel;
    }

    /// <summary>
    /// Gets the underlying deterministic transition relation, or <see langword="null"/> for an uninitialized
    /// <see langword="default"/> run.
    /// </summary>
    public IDeterministicTransitionRelation<TState, TLabel>? Relation => _relation;

    /// <summary>
    /// Gets the underlying deterministic transition system when <see cref="Relation"/> implements
    /// <see cref="IDeterministicTransitionSystem{TState, TLabel}"/>; otherwise <see langword="null"/>.
    /// </summary>
    public IDeterministicTransitionSystem<TState, TLabel>? System =>
        _relation as IDeterministicTransitionSystem<TState, TLabel>;

    /// <summary>
    /// Gets a value indicating whether the run is currently at a valid state (no undefined transition has occurred
    /// and the run is initialized).
    /// </summary>
    public bool IsDefined => _isDefined;

    /// <summary>
    /// Gets a value indicating whether this run encountered an undefined transition during a lenient step.
    /// </summary>
    public bool HasFailed => _hasFailed;

    /// <summary>
    /// Gets the first label that caused this run to become undefined, or <see langword="default"/> if
    /// <see cref="HasFailed"/> is <see langword="false"/>.
    /// </summary>
    public TLabel? FailedLabel => _hasFailed ? _failedLabel : default;

    /// <summary>
    /// Gets the current state of the run.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="IsDefined"/> is <see langword="false"/>.</exception>
    public TState State => _isDefined
        ? _state
        : throw new InvalidOperationException(
            _hasFailed
                ? $"The run is undefined (failed on label '{_failedLabel}')."
                : "The run is not initialized.");

    /// <summary>
    /// Gets a value indicating whether the run is defined and its current state is marked.
    /// </summary>
    public bool IsMarked => _isDefined && _isMarked is not null && _isMarked(_state);

    /// <summary>
    /// Gets the ordered sequence of labels that have been applied successfully in this run.
    /// </summary>
    public IReadOnlyList<TLabel> Trace =>
        _traceTail is null ? Array.Empty<TLabel>() : _traceTail.AsReadOnlyList();

    /// <summary>
    /// Gets the labels enabled at the current state, or an empty sequence if <see cref="IsDefined"/> is
    /// <see langword="false"/>.
    /// </summary>
    public IEnumerable<TLabel> Enabled =>
        _isDefined && _relation is not null ? _relation.Enabled(_state) : Array.Empty<TLabel>();

    /// <summary>
    /// Applies <paramref name="label"/> leniently. If the run is already undefined, it stays unchanged (preserving
    /// the first failure); if <paramref name="label"/> is not defined at the current state, returns a stuck run
    /// with <see cref="IsDefined"/> equal to <see langword="false"/> and <see cref="FailedLabel"/> set to
    /// <paramref name="label"/>.
    /// </summary>
    /// <param name="label">The label to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The next run value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="label"/> is <see langword="null"/>.</exception>
    public Run<TState, TLabel> Then(TLabel label)
    {
        if (label is null) throw new ArgumentNullException(nameof(label));
        if (!_isDefined || _relation is null) return this;

        if (_relation.TryStep(_state, label, out var next))
        {
            return new Run<TState, TLabel>(
                _relation,
                _isMarked,
                next,
                SystemsTraceNode<TLabel>.Append(_traceTail, label),
                isDefined: true,
                hasFailed: false,
                failedLabel: default);
        }

        return new Run<TState, TLabel>(
            _relation,
            _isMarked,
            _state,
            _traceTail,
            isDefined: false,
            hasFailed: true,
            failedLabel: label);
    }

    /// <summary>
    /// Applies each label in <paramref name="labels"/> leniently in order, stopping as soon as the run becomes
    /// undefined.
    /// </summary>
    /// <param name="labels">The sequence of labels to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting run value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="labels"/> is <see langword="null"/>.</exception>
    public Run<TState, TLabel> Then(IEnumerable<TLabel> labels)
    {
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        var current = this;
        if (!current._isDefined) return current;

        foreach (var label in labels)
        {
            current = current.Then(label);
            if (!current._isDefined) break;
        }

        return current;
    }

    /// <summary>
    /// Applies each label in <paramref name="labels"/> leniently in order, stopping as soon as the run becomes
    /// undefined.
    /// </summary>
    /// <param name="labels">The labels to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting run value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="labels"/> is <see langword="null"/>.</exception>
    public Run<TState, TLabel> Then(params TLabel[] labels)
    {
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        var current = this;
        if (!current._isDefined) return current;

        for (var i = 0; i < labels.Length; i++)
        {
            current = current.Then(labels[i]);
            if (!current._isDefined) break;
        }

        return current;
    }

    /// <summary>
    /// Applies <paramref name="label"/> strictly, throwing <see cref="UndefinedTransitionException"/> when this run
    /// is undefined or <paramref name="label"/> is not enabled at the current state.
    /// </summary>
    /// <param name="label">The label to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The advanced run value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="label"/> is <see langword="null"/>.</exception>
    /// <exception cref="UndefinedTransitionException">
    /// Thrown when this run is undefined or <paramref name="label"/> is not defined at <see cref="State"/>.
    /// </exception>
    public Run<TState, TLabel> Step(TLabel label)
    {
        if (label is null) throw new ArgumentNullException(nameof(label));
        if (!_isDefined || _relation is null)
        {
            var msg = _hasFailed
                ? $"Cannot apply label '{label}' to a stuck run that previously failed on '{_failedLabel}'."
                : $"Cannot apply label '{label}' to an uninitialized run.";
            throw new UndefinedTransitionException(_hasFailed ? (object?)_state : null, label, msg);
        }

        if (_relation.TryStep(_state, label, out var next))
        {
            return new Run<TState, TLabel>(
                _relation,
                _isMarked,
                next,
                SystemsTraceNode<TLabel>.Append(_traceTail, label),
                isDefined: true,
                hasFailed: false,
                failedLabel: default);
        }

        throw new UndefinedTransitionException(_state, label);
    }

    /// <summary>
    /// Applies each label in <paramref name="labels"/> strictly in order, throwing
    /// <see cref="UndefinedTransitionException"/> on the first undefined step.
    /// </summary>
    /// <param name="labels">The sequence of labels to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The advanced run value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="labels"/> is <see langword="null"/>.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any step is undefined.</exception>
    public Run<TState, TLabel> Step(IEnumerable<TLabel> labels)
    {
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        var current = this;
        foreach (var label in labels)
            current = current.Step(label);
        return current;
    }

    /// <summary>
    /// Applies each label in <paramref name="labels"/> strictly in order, throwing
    /// <see cref="UndefinedTransitionException"/> on the first undefined step.
    /// </summary>
    /// <param name="labels">The labels to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The advanced run value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="labels"/> is <see langword="null"/>.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any step is undefined.</exception>
    public Run<TState, TLabel> Step(params TLabel[] labels)
    {
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        var current = this;
        for (var i = 0; i < labels.Length; i++)
            current = current.Step(labels[i]);
        return current;
    }

    /// <summary>
    /// Attempts to apply <paramref name="label"/> to this run without throwing.
    /// </summary>
    /// <param name="label">The label to apply. Must not be <see langword="null"/>.</param>
    /// <param name="next">
    /// When this method returns <see langword="true"/>, the advanced run; otherwise <see langword="default"/>.
    /// </param>
    /// <returns><see langword="true"/> if this run is defined and <paramref name="label"/> was applied; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="label"/> is <see langword="null"/>.</exception>
    public bool TryStep(TLabel label, out Run<TState, TLabel> next)
    {
        if (label is null) throw new ArgumentNullException(nameof(label));
        if (_isDefined && _relation is not null && _relation.TryStep(_state, label, out var nextState))
        {
            next = new Run<TState, TLabel>(
                _relation,
                _isMarked,
                nextState,
                SystemsTraceNode<TLabel>.Append(_traceTail, label),
                isDefined: true,
                hasFailed: false,
                failedLabel: default);
            return true;
        }

        next = default;
        return false;
    }

    /// <summary>Lenient pipe operator equivalent to <see cref="Then(TLabel)"/>.</summary>
    /// <param name="run">The current run.</param>
    /// <param name="label">The label to apply.</param>
    /// <returns>The next run value (stuck if <paramref name="label"/> is undefined).</returns>
    public static Run<TState, TLabel> operator |(Run<TState, TLabel> run, TLabel label) => run.Then(label);

    /// <summary>Lenient sequence pipe operator equivalent to <see cref="Then(IEnumerable{TLabel})"/>.</summary>
    /// <param name="run">The current run.</param>
    /// <param name="labels">The sequence of labels to apply.</param>
    /// <returns>The resulting run value.</returns>
    public static Run<TState, TLabel> operator |(Run<TState, TLabel> run, IEnumerable<TLabel> labels) => run.Then(labels);

    /// <summary>Strict step operator equivalent to <see cref="Step(TLabel)"/>.</summary>
    /// <param name="run">The current run.</param>
    /// <param name="label">The label to apply.</param>
    /// <returns>The advanced run value.</returns>
    /// <exception cref="UndefinedTransitionException">Thrown when <paramref name="label"/> is not defined.</exception>
    public static Run<TState, TLabel> operator >>(Run<TState, TLabel> run, TLabel label) => run.Step(label);

    /// <summary>Strict sequence step operator equivalent to <see cref="Step(IEnumerable{TLabel})"/>.</summary>
    /// <param name="run">The current run.</param>
    /// <param name="labels">The sequence of labels to apply.</param>
    /// <returns>The advanced run value.</returns>
    /// <exception cref="UndefinedTransitionException">Thrown when any step is not defined.</exception>
    public static Run<TState, TLabel> operator >>(Run<TState, TLabel> run, IEnumerable<TLabel> labels) => run.Step(labels);

    /// <summary>
    /// Deconstructs this run into its current state (or <see langword="default"/> if undefined) and defined flag,
    /// without throwing when the run is stuck.
    /// </summary>
    /// <param name="state">The current state if <paramref name="isDefined"/> is <see langword="true"/>; otherwise <see langword="default"/>.</param>
    /// <param name="isDefined">The value of <see cref="IsDefined"/>.</param>
    public void Deconstruct([MaybeNull] out TState state, out bool isDefined)
    {
        isDefined = _isDefined;
        state = _isDefined ? _state : default!;
    }

    /// <summary>
    /// Deconstructs this run into its current state (or <see langword="default"/> if undefined), defined flag, and
    /// applied trace, without throwing when the run is stuck.
    /// </summary>
    /// <param name="state">The current state if <paramref name="isDefined"/> is <see langword="true"/>; otherwise <see langword="default"/>.</param>
    /// <param name="isDefined">The value of <see cref="IsDefined"/>.</param>
    /// <param name="trace">The value of <see cref="Trace"/>.</param>
    public void Deconstruct([MaybeNull] out TState state, out bool isDefined, out IReadOnlyList<TLabel> trace)
    {
        isDefined = _isDefined;
        state = _isDefined ? _state : default!;
        trace = Trace;
    }

    /// <inheritdoc />
    public bool Equals(Run<TState, TLabel> other)
    {
        if (_isDefined != other._isDefined || _hasFailed != other._hasFailed)
            return false;

        if (!EqualityComparer<IDeterministicTransitionRelation<TState, TLabel>?>.Default.Equals(_relation, other._relation))
            return false;

        if (_isDefined)
        {
            if (!EqualityComparer<TState>.Default.Equals(_state, other._state))
                return false;
            if (IsMarked != other.IsMarked)
                return false;
        }
        else if (_hasFailed)
        {
            if (!EqualityComparer<TLabel?>.Default.Equals(_failedLabel, other._failedLabel))
                return false;
        }

        return SystemsTraceNode<TLabel>.SequenceEqual(_traceTail, other._traceTail);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Run<TState, TLabel> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(_relation);
        hc.Add(_isDefined);
        hc.Add(_hasFailed);
        if (_isDefined)
        {
            hc.Add(_state);
            hc.Add(IsMarked);
        }
        else if (_hasFailed)
        {
            hc.Add(_failedLabel);
        }
        hc.Add(SystemsTraceNode<TLabel>.ComputeHashCode(_traceTail));
        return hc.ToHashCode();
    }

    /// <summary>Value equality comparison for two runs.</summary>
    /// <param name="left">The first run to compare.</param>
    /// <param name="right">The second run to compare.</param>
    /// <returns><see langword="true"/> if both runs refer to the same transition relation and have the same status (defined or stuck), current state and trace; otherwise, <see langword="false"/>.</returns>
    public static bool operator ==(Run<TState, TLabel> left, Run<TState, TLabel> right) => left.Equals(right);

    /// <summary>Value inequality comparison for two runs.</summary>
    /// <param name="left">The first run to compare.</param>
    /// <param name="right">The second run to compare.</param>
    /// <returns><see langword="true"/> if the two runs are not value-equal; otherwise, <see langword="false"/>.</returns>
    public static bool operator !=(Run<TState, TLabel> left, Run<TState, TLabel> right) => !left.Equals(right);

    /// <summary>Returns a concise human-readable description of the run state and trace.</summary>
    /// <returns>A formatted string representing this run.</returns>
    public override string ToString()
    {
        if (_isDefined)
        {
            var mark = IsMarked ? "*" : string.Empty;
            var trace = Trace;
            return trace.Count == 0
                ? $"{_state}{mark}"
                : $"{_state}{mark} [{string.Join(", ", trace)}]";
        }

        if (_hasFailed)
        {
            var trace = Trace;
            return trace.Count == 0
                ? $"<undefined: failed on '{_failedLabel}'>"
                : $"<undefined: failed on '{_failedLabel}' after [{string.Join(", ", trace)}]>";
        }

        return "<uninitialized>";
    }
}

/// <summary>
/// Generic factory methods for creating <see cref="Run{TState, TLabel}"/> and <see cref="SetRun{TState, TLabel}"/>
/// instances from transition relations and labelled transition systems.
/// </summary>
public static class Run
{
    /// <summary>
    /// Creates a <see cref="Run{TState, TLabel}"/> starting at <see cref="IDeterministicTransitionSystem{TState, TLabel}.InitialState"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <returns>A run positioned at the initial state with an empty trace.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="system"/> has no initial state.</exception>
    public static Run<TState, TLabel> From<TState, TLabel>(IDeterministicTransitionSystem<TState, TLabel> system)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return new Run<TState, TLabel>(
            system,
            system.IsMarked,
            system.InitialState,
            traceTail: null,
            isDefined: true,
            hasFailed: false,
            failedLabel: default);
    }

    /// <summary>
    /// Creates a <see cref="Run{TState, TLabel}"/> over <paramref name="system"/> starting at an arbitrary
    /// <paramref name="initialState"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <param name="initialState">The starting state.</param>
    /// <returns>A run positioned at <paramref name="initialState"/> with an empty trace.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="initialState"/> is <see langword="null"/>.
    /// </exception>
    public static Run<TState, TLabel> From<TState, TLabel>(
        IDeterministicTransitionSystem<TState, TLabel> system,
        TState initialState)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (initialState is null) throw new ArgumentNullException(nameof(initialState));
        return new Run<TState, TLabel>(
            system,
            system.IsMarked,
            initialState,
            traceTail: null,
            isDefined: true,
            hasFailed: false,
            failedLabel: default);
    }

    /// <summary>
    /// Creates a <see cref="Run{TState, TLabel}"/> over a deterministic transition relation starting at
    /// <paramref name="initialState"/> with an optional marking predicate.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="relation">The deterministic transition relation.</param>
    /// <param name="initialState">The starting state.</param>
    /// <param name="isMarked">
    /// Optional predicate indicating marked states. When <see langword="null"/>, <see cref="Run{TState, TLabel}.IsMarked"/>
    /// is always <see langword="false"/> unless <paramref name="relation"/> is an
    /// <see cref="ILabelledTransitionSystem{TState, TLabel}"/>, in which case its <c>IsMarked</c> method is used.
    /// </param>
    /// <returns>A run positioned at <paramref name="initialState"/> with an empty trace.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="relation"/> or <paramref name="initialState"/> is <see langword="null"/>.
    /// </exception>
    public static Run<TState, TLabel> From<TState, TLabel>(
        IDeterministicTransitionRelation<TState, TLabel> relation,
        TState initialState,
        Func<TState, bool>? isMarked = null)
        where TState : notnull
        where TLabel : notnull
    {
        if (relation is null) throw new ArgumentNullException(nameof(relation));
        if (initialState is null) throw new ArgumentNullException(nameof(initialState));
        var markedPredicate = isMarked ?? (relation is ILabelledTransitionSystem<TState, TLabel> lts ? lts.IsMarked : null);
        return new Run<TState, TLabel>(
            relation,
            markedPredicate,
            initialState,
            traceTail: null,
            isDefined: true,
            hasFailed: false,
            failedLabel: default);
    }

    /// <summary>
    /// Creates a set-valued <see cref="SetRun{TState, TLabel}"/> starting from
    /// <see cref="ILabelledTransitionSystem{TState, TLabel}.InitialStates"/> (closed under
    /// <see cref="Epsilon.EpsilonEvent"/> transitions when applicable).
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <returns>A set-valued run positioned at the initial state estimate.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static SetRun<TState, TLabel> FromSet<TState, TLabel>(ILabelledTransitionSystem<TState, TLabel> system)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return SetRun<TState, TLabel>.Create(system, system.InitialStates, system.IsMarked);
    }

    /// <summary>
    /// Creates a set-valued <see cref="SetRun{TState, TLabel}"/> over <paramref name="relation"/> starting from
    /// <paramref name="initialStates"/> (closed under <see cref="Epsilon.EpsilonEvent"/> transitions when applicable).
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="relation">The transition relation.</param>
    /// <param name="initialStates">The starting set of states.</param>
    /// <param name="isMarked">
    /// Optional predicate indicating marked states. Defaults to the system's <c>IsMarked</c> if
    /// <paramref name="relation"/> implements <see cref="ILabelledTransitionSystem{TState, TLabel}"/>.
    /// </param>
    /// <returns>A set-valued run positioned at the initial state estimate.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="relation"/> or <paramref name="initialStates"/> is <see langword="null"/>.
    /// </exception>
    public static SetRun<TState, TLabel> FromSet<TState, TLabel>(
        ITransitionRelation<TState, TLabel> relation,
        IEnumerable<TState> initialStates,
        Func<TState, bool>? isMarked = null)
        where TState : notnull
        where TLabel : notnull
    {
        if (relation is null) throw new ArgumentNullException(nameof(relation));
        if (initialStates is null) throw new ArgumentNullException(nameof(initialStates));
        var markedPredicate = isMarked ?? (relation is ILabelledTransitionSystem<TState, TLabel> lts ? lts.IsMarked : null);
        return SetRun<TState, TLabel>.Create(relation, initialStates, markedPredicate);
    }
}
