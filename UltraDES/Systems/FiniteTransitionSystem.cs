#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.Systems;

/// <summary>
/// An immutable, explicitly stored finite labelled transition system <c>G = (X, Σ, δ, X0, Xm)</c>.
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The transition label type.</typeparam>
/// <remarks>
/// <para>
/// Returned by <see cref="TransitionSystemAlgorithms.ReachabilityGraph{TState, TLabel}"/> and also constructible
/// directly as an in-memory finite transition system. All state, initial-state, alphabet, marked-state and
/// transition collections are defensively copied and deduplicated at construction, and outgoing adjacency tables
/// are indexed for O(1) expected lookup in <see cref="Enabled(TState)"/> and
/// <see cref="Successors(TState, TLabel)"/>.
/// </para>
/// <para>
/// Reference: C. G. Cassandras and S. Lafortune, <i>Introduction to Discrete Event Systems</i>, 2nd ed.,
/// Springer, 2008, §2.2; R. M. Keller, "Formal verification of parallel programs", Communications of the ACM
/// 19(7), 371-384, 1976.
/// </para>
/// </remarks>
public sealed class FiniteTransitionSystem<TState, TLabel> : IFiniteTransitionSystem<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    private readonly TState[] _states;
    private readonly TState[] _initialStates;
    private readonly TLabel[] _alphabet;
    private readonly (TState Source, TLabel Label, TState Target)[] _edges;
    private readonly TState[] _markedStates;
    private readonly HashSet<TState> _markedSet;
    private readonly Dictionary<TState, Dictionary<TLabel, TState[]>> _adjacency;
    private readonly Dictionary<TState, TLabel[]> _enabledByState;

    /// <summary>
    /// Initializes a new immutable <see cref="FiniteTransitionSystem{TState, TLabel}"/> from its components.
    /// </summary>
    /// <param name="name">The display name of the system (treated as empty string if <see langword="null"/>).</param>
    /// <param name="states">The states of the system. Must not be <see langword="null"/>.</param>
    /// <param name="initialStates">The initial states <c>X0</c>. Must not be <see langword="null"/>.</param>
    /// <param name="alphabet">The alphabet <c>Σ</c>. Must not be <see langword="null"/>.</param>
    /// <param name="edges">The directed transitions <c>(Source, Label, Target)</c>. Must not be <see langword="null"/>.</param>
    /// <param name="markedStates">The marked (final/accepting) states <c>Xm</c>. Must not be <see langword="null"/>.</param>
    /// <param name="stateComparer">Optional equality comparer for states; defaults to <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <param name="labelComparer">Optional equality comparer for labels; defaults to <see cref="EqualityComparer{T}.Default"/>.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="states"/>, <paramref name="initialStates"/>, <paramref name="alphabet"/>,
    /// <paramref name="edges"/>, or <paramref name="markedStates"/> is <see langword="null"/>.
    /// </exception>
    public FiniteTransitionSystem(
        string name,
        IEnumerable<TState> states,
        IEnumerable<TState> initialStates,
        IEnumerable<TLabel> alphabet,
        IEnumerable<(TState Source, TLabel Label, TState Target)> edges,
        IEnumerable<TState> markedStates,
        IEqualityComparer<TState>? stateComparer = null,
        IEqualityComparer<TLabel>? labelComparer = null)
    {
        if (states is null) throw new ArgumentNullException(nameof(states));
        if (initialStates is null) throw new ArgumentNullException(nameof(initialStates));
        if (alphabet is null) throw new ArgumentNullException(nameof(alphabet));
        if (edges is null) throw new ArgumentNullException(nameof(edges));
        if (markedStates is null) throw new ArgumentNullException(nameof(markedStates));

        var sCmp = stateComparer ?? EqualityComparer<TState>.Default;
        var lCmp = labelComparer ?? EqualityComparer<TLabel>.Default;

        Name = name ?? string.Empty;

        var stateSet = new HashSet<TState>(sCmp);
        var stateList = new List<TState>();
        void AddState(TState s)
        {
            if (stateSet.Add(s)) stateList.Add(s);
        }

        foreach (var s in states) AddState(s);

        var initSet = new HashSet<TState>(sCmp);
        var initList = new List<TState>();
        foreach (var s in initialStates)
        {
            AddState(s);
            if (initSet.Add(s)) initList.Add(s);
        }

        var alphaSet = new HashSet<TLabel>(lCmp);
        var alphaList = new List<TLabel>();
        void AddLabel(TLabel l)
        {
            if (alphaSet.Add(l)) alphaList.Add(l);
        }

        foreach (var l in alphabet) AddLabel(l);

        var adjBuilder = new Dictionary<TState, Dictionary<TLabel, List<TState>>>(sCmp);
        var adjSeen = new Dictionary<TState, Dictionary<TLabel, HashSet<TState>>>(sCmp);
        var edgeList = new List<(TState Source, TLabel Label, TState Target)>();

        foreach (var (src, lbl, dst) in edges)
        {
            AddState(src);
            AddState(dst);
            AddLabel(lbl);

            if (!adjSeen.TryGetValue(src, out var seenByLabel))
            {
                seenByLabel = new Dictionary<TLabel, HashSet<TState>>(lCmp);
                adjSeen[src] = seenByLabel;
                adjBuilder[src] = new Dictionary<TLabel, List<TState>>(lCmp);
            }

            if (!seenByLabel.TryGetValue(lbl, out var dstSet))
            {
                dstSet = new HashSet<TState>(sCmp);
                seenByLabel[lbl] = dstSet;
                adjBuilder[src][lbl] = new List<TState>();
            }

            if (dstSet.Add(dst))
            {
                adjBuilder[src][lbl].Add(dst);
                edgeList.Add((src, lbl, dst));
            }
        }

        _markedSet = new HashSet<TState>(sCmp);
        var markedList = new List<TState>();
        foreach (var m in markedStates)
        {
            if (_markedSet.Add(m)) markedList.Add(m);
        }

        _states = stateList.ToArray();
        _initialStates = initList.ToArray();
        _alphabet = alphaList.ToArray();
        _edges = edgeList.ToArray();
        _markedStates = markedList.ToArray();

        _adjacency = new Dictionary<TState, Dictionary<TLabel, TState[]>>(adjBuilder.Count, sCmp);
        _enabledByState = new Dictionary<TState, TLabel[]>(adjBuilder.Count, sCmp);
        foreach (var kv in adjBuilder)
        {
            var inner = new Dictionary<TLabel, TState[]>(kv.Value.Count, lCmp);
            var enabled = new TLabel[kv.Value.Count];
            var idx = 0;
            foreach (var lkv in kv.Value)
            {
                inner[lkv.Key] = lkv.Value.ToArray();
                enabled[idx++] = lkv.Key;
            }
            _adjacency[kv.Key] = inner;
            _enabledByState[kv.Key] = enabled;
        }
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>Gets all distinct states of the system in insertion/discovery order.</summary>
    public IReadOnlyList<TState> States => _states;

    /// <summary>Gets all distinct initial states of the system.</summary>
    public IReadOnlyList<TState> InitialStates => _initialStates;

    /// <summary>Gets all distinct labels in the alphabet of the system.</summary>
    public IReadOnlyList<TLabel> Alphabet => _alphabet;

    /// <summary>Gets all distinct directed edges of the system.</summary>
    public IReadOnlyList<(TState Source, TLabel Label, TState Target)> Edges => _edges;

    /// <summary>Gets all distinct marked (accepting/final) states of the system.</summary>
    public IReadOnlyList<TState> MarkedStates => _markedStates;

    IEnumerable<TState> IFiniteTransitionSystem<TState, TLabel>.States => _states;

    IEnumerable<TState> ILabelledTransitionSystem<TState, TLabel>.InitialStates => _initialStates;

    IEnumerable<TLabel> ITransitionRelation<TState, TLabel>.Alphabet => _alphabet;

    IEnumerable<(TState Source, TLabel Label, TState Target)> IFiniteTransitionSystem<TState, TLabel>.Edges => _edges;

    /// <inheritdoc />
    public IEnumerable<TLabel> Enabled(TState state) =>
        _enabledByState.TryGetValue(state, out var labels) ? labels : Array.Empty<TLabel>();

    /// <inheritdoc />
    public IEnumerable<TState> Successors(TState state, TLabel label) =>
        _adjacency.TryGetValue(state, out var byLabel) && byLabel.TryGetValue(label, out var targets)
            ? targets
            : Array.Empty<TState>();

    /// <inheritdoc />
    public bool IsMarked(TState state) => _markedSet.Contains(state);

    /// <summary>Returns <see cref="Name"/>.</summary>
    /// <returns>The name of this transition system.</returns>
    public override string ToString() => Name;
}
