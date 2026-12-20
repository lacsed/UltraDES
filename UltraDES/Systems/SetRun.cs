#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.Systems;

/// <summary>
/// Represents an immutable, set-valued execution trace through a (possibly nondeterministic or epsilon-labelled)
/// transition relation (<see cref="ITransitionRelation{TState, TLabel}"/>).
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The transition label type.</typeparam>
/// <remarks>
/// <para>
/// At every step, <see cref="States"/> holds the current set of reachable states (the state estimate). When
/// <typeparamref name="TLabel"/> accepts <see cref="Epsilon"/> (e.g., <see cref="AbstractEvent"/>), the initial
/// state set and every step result are automatically closed under <see cref="Epsilon.EpsilonEvent"/> transitions,
/// matching the subset construction of <see cref="NondeterministicFiniteAutomaton.Determinize"/>
/// (Cassandras and Lafortune 2008, §2.2.2).
/// </para>
/// <para>
/// Stepping with a label that has no outgoing transition from any state in <see cref="States"/> yields an empty run
/// (<see cref="IsEmpty"/> is <see langword="true"/>). Further steps on an empty run are idempotent and leave the
/// run empty.
/// </para>
/// </remarks>
public readonly struct SetRun<TState, TLabel> : IEquatable<SetRun<TState, TLabel>>
    where TState : notnull
    where TLabel : notnull
{
    private readonly ITransitionRelation<TState, TLabel>? _relation;
    private readonly Func<TState, bool>? _isMarked;
    private readonly TState[]? _states;
    private readonly SystemsTraceNode<TLabel>? _traceTail;

    private SetRun(
        ITransitionRelation<TState, TLabel> relation,
        Func<TState, bool>? isMarked,
        TState[] states,
        SystemsTraceNode<TLabel>? traceTail)
    {
        _relation = relation;
        _isMarked = isMarked;
        _states = states;
        _traceTail = traceTail;
    }

    internal static SetRun<TState, TLabel> Create(
        ITransitionRelation<TState, TLabel> relation,
        IEnumerable<TState> initialStates,
        Func<TState, bool>? isMarked)
    {
        var set = new HashSet<TState>(initialStates);
        if (set.Count > 0 && TransitionSystemAlgorithms.TryGetEpsilon<TLabel>(out var eps))
            TransitionSystemAlgorithms.ExpandEpsilonClosure(relation, set, eps!);

        var arr = set.Count == 0 ? Array.Empty<TState>() : set.ToArray();
        return new SetRun<TState, TLabel>(relation, isMarked, arr, traceTail: null);
    }

    /// <summary>
    /// Gets the underlying transition relation, or <see langword="null"/> for an uninitialized
    /// <see langword="default"/> run.
    /// </summary>
    public ITransitionRelation<TState, TLabel>? Relation => _relation;

    /// <summary>
    /// Gets the underlying labelled transition system when <see cref="Relation"/> implements
    /// <see cref="ILabelledTransitionSystem{TState, TLabel}"/>; otherwise <see langword="null"/>.
    /// </summary>
    public ILabelledTransitionSystem<TState, TLabel>? System =>
        _relation as ILabelledTransitionSystem<TState, TLabel>;

    /// <summary>Gets the current set of states (epsilon-closed when applicable).</summary>
    public IReadOnlyCollection<TState> States =>
        _states is null || _states.Length == 0
            ? Array.Empty<TState>()
            : new SystemsReadOnlyTrace<TState>(_states);

    /// <summary>Gets a value indicating whether the current state set is empty.</summary>
    public bool IsEmpty => _states is null || _states.Length == 0;

    /// <summary>
    /// Gets a value indicating whether at least one state in <see cref="States"/> is marked.
    /// </summary>
    public bool ContainsMarked
    {
        get
        {
            if (_states is null || _states.Length == 0 || _isMarked is null) return false;
            for (var i = 0; i < _states.Length; i++)
            {
                if (_isMarked(_states[i])) return true;
            }
            return false;
        }
    }

    /// <summary>Gets the ordered sequence of labels applied successfully so far.</summary>
    public IReadOnlyList<TLabel> Trace =>
        _traceTail is null ? Array.Empty<TLabel>() : _traceTail.AsReadOnlyList();

    /// <summary>
    /// Gets the distinct observable labels enabled in at least one state of <see cref="States"/> (excluding
    /// <see cref="Epsilon.EpsilonEvent"/> when <typeparamref name="TLabel"/> accepts it).
    /// </summary>
    public IEnumerable<TLabel> Enabled
    {
        get
        {
            if (_states is null || _states.Length == 0 || _relation is null)
                return Array.Empty<TLabel>();

            var hasEps = TransitionSystemAlgorithms.TryGetEpsilon<TLabel>(out var eps);
            var seen = new HashSet<TLabel>();
            var list = new List<TLabel>();
            for (var i = 0; i < _states.Length; i++)
            {
                foreach (var lbl in _relation.Enabled(_states[i]))
                {
                    if (hasEps && EqualityComparer<TLabel>.Default.Equals(lbl, eps!))
                        continue;
                    if (seen.Add(lbl))
                        list.Add(lbl);
                }
            }
            return list;
        }
    }

    /// <summary>
    /// Advances the current state set by <paramref name="label"/> (taking epsilon-closures when applicable).
    /// If no state in <see cref="States"/> has a successor under <paramref name="label"/>, returns an empty
    /// <see cref="SetRun{TState, TLabel}"/>; stepping an already empty run is idempotent.
    /// </summary>
    /// <param name="label">The label to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The next set-valued run.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="label"/> is <see langword="null"/>.</exception>
    public SetRun<TState, TLabel> Then(TLabel label)
    {
        if (label is null) throw new ArgumentNullException(nameof(label));
        if (_relation is null || _states is null || _states.Length == 0) return this;

        var hasEps = TransitionSystemAlgorithms.TryGetEpsilon<TLabel>(out var eps);
        if (hasEps && EqualityComparer<TLabel>.Default.Equals(label, eps!))
        {
            // States are already epsilon-closed; silent move keeps the same state estimate.
            return new SetRun<TState, TLabel>(
                _relation,
                _isMarked,
                _states,
                SystemsTraceNode<TLabel>.Append(_traceTail, label));
        }

        var nextSet = new HashSet<TState>();
        for (var i = 0; i < _states.Length; i++)
        {
            foreach (var succ in _relation.Successors(_states[i], label))
                nextSet.Add(succ);
        }

        if (nextSet.Count == 0)
        {
            return new SetRun<TState, TLabel>(
                _relation,
                _isMarked,
                Array.Empty<TState>(),
                _traceTail);
        }

        if (hasEps)
            TransitionSystemAlgorithms.ExpandEpsilonClosure(_relation, nextSet, eps!);

        return new SetRun<TState, TLabel>(
            _relation,
            _isMarked,
            nextSet.ToArray(),
            SystemsTraceNode<TLabel>.Append(_traceTail, label));
    }

    /// <summary>Applies each label in <paramref name="labels"/> in order, stopping early if the state set becomes empty.</summary>
    /// <param name="labels">The sequence of labels to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting set-valued run.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="labels"/> is <see langword="null"/>.</exception>
    public SetRun<TState, TLabel> Then(IEnumerable<TLabel> labels)
    {
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        var current = this;
        if (current.IsEmpty) return current;

        foreach (var label in labels)
        {
            current = current.Then(label);
            if (current.IsEmpty) break;
        }

        return current;
    }

    /// <summary>Applies each label in <paramref name="labels"/> in order, stopping early if the state set becomes empty.</summary>
    /// <param name="labels">The labels to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting set-valued run.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="labels"/> is <see langword="null"/>.</exception>
    public SetRun<TState, TLabel> Then(params TLabel[] labels)
    {
        if (labels is null) throw new ArgumentNullException(nameof(labels));
        var current = this;
        if (current.IsEmpty) return current;

        for (var i = 0; i < labels.Length; i++)
        {
            current = current.Then(labels[i]);
            if (current.IsEmpty) break;
        }

        return current;
    }

    /// <summary>Pipe operator equivalent to <see cref="Then(TLabel)"/>.</summary>
    /// <param name="run">The current set-valued run.</param>
    /// <param name="label">The label to apply.</param>
    /// <returns>The next set-valued run.</returns>
    public static SetRun<TState, TLabel> operator |(SetRun<TState, TLabel> run, TLabel label) => run.Then(label);

    /// <summary>Sequence pipe operator equivalent to <see cref="Then(IEnumerable{TLabel})"/>.</summary>
    /// <param name="run">The current set-valued run.</param>
    /// <param name="labels">The sequence of labels to apply.</param>
    /// <returns>The resulting set-valued run.</returns>
    public static SetRun<TState, TLabel> operator |(SetRun<TState, TLabel> run, IEnumerable<TLabel> labels) => run.Then(labels);

    /// <inheritdoc />
    public bool Equals(SetRun<TState, TLabel> other)
    {
        if (!EqualityComparer<ITransitionRelation<TState, TLabel>?>.Default.Equals(_relation, other._relation))
            return false;

        var lenA = _states?.Length ?? 0;
        var lenB = other._states?.Length ?? 0;
        if (lenA != lenB) return false;

        if (!SystemsTraceNode<TLabel>.SequenceEqual(_traceTail, other._traceTail))
            return false;

        if (lenA == 0) return true;

        var setA = new HashSet<TState>(_states!);
        return setA.SetEquals(other._states!);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SetRun<TState, TLabel> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(_relation);
        hc.Add(_states?.Length ?? 0);
        if (_states is not null)
        {
            // Order-independent hash for the state set.
            var setHash = 0;
            for (var i = 0; i < _states.Length; i++)
                setHash ^= EqualityComparer<TState>.Default.GetHashCode(_states[i]);
            hc.Add(setHash);
        }
        hc.Add(SystemsTraceNode<TLabel>.ComputeHashCode(_traceTail));
        return hc.ToHashCode();
    }

    /// <summary>Value equality comparison for two set-valued runs.</summary>
    /// <param name="left">The first set-valued run to compare.</param>
    /// <param name="right">The second set-valued run to compare.</param>
    /// <returns><see langword="true"/> if both runs refer to the same transition relation and have the same set of current states and the same trace; otherwise, <see langword="false"/>.</returns>
    public static bool operator ==(SetRun<TState, TLabel> left, SetRun<TState, TLabel> right) => left.Equals(right);

    /// <summary>Value inequality comparison for two set-valued runs.</summary>
    /// <param name="left">The first set-valued run to compare.</param>
    /// <param name="right">The second set-valued run to compare.</param>
    /// <returns><see langword="true"/> if the two set-valued runs are not value-equal; otherwise, <see langword="false"/>.</returns>
    public static bool operator !=(SetRun<TState, TLabel> left, SetRun<TState, TLabel> right) => !left.Equals(right);

    /// <summary>Returns a concise representation of the state estimate and applied trace.</summary>
    /// <returns>A formatted string representing this set-valued run.</returns>
    public override string ToString()
    {
        var isMarked = _isMarked;
        var statesPart = _states is null || _states.Length == 0
            ? "{}"
            : "{" + string.Join(", ", _states.Select(s => isMarked is not null && isMarked(s) ? $"{s}*" : s.ToString())) + "}";
        var trace = Trace;
        return trace.Count == 0 ? statesPart : $"{statesPart} [{string.Join(", ", trace)}]";
    }
}
