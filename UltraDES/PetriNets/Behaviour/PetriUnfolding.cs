#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets;

/// <summary>Sets the initial cut and optional size limit for a safe-net unfolding.</summary>
/// <remarks>See McMillan, “A Technique of State Space Search Based on Unfolding” (1995).</remarks>
public sealed class UnfoldingOptions
{
    /// <summary>Creates options with an empty initial marking and no explicit event limit.</summary>
    public UnfoldingOptions() { }

    /// <summary>Gets or sets the initial marking; each place must have zero or one token.</summary>
    public Marking InitialMarking { get; set; } = Marking.Of();

    /// <summary>Gets or sets the nonnegative limit on events including cut-offs, defaulting to the largest integer.</summary>
    public int MaxEvents { get; set; } = int.MaxValue;
}

/// <summary>Represents a condition or event in a single occurrence net.</summary>
/// <remarks>Relations use causal histories, including inherited conflict, as in Esparza, Römer and Vogler (2002).</remarks>
public abstract class UnfoldingNode
{
    private readonly object _owner;
    internal abstract UnfoldingEvent? History { get; }

    internal UnfoldingNode(object owner, int id)
    {
        _owner = owner;
        Id = id;
    }

    /// <summary>Gets the zero-based identifier within the conditions or the events of this prefix.</summary>
    public int Id { get; }

    /// <summary>Tests strict causality in the occurrence net.</summary>
    /// <param name="other">Another node of the same prefix.</param>
    /// <returns>True if there is a nonempty directed path from this node to the other node.</returns>
    /// <remarks>Uses the local configuration of the last causal event (McMillan, 1995).</remarks>
    public bool IsCausalPredecessorOf(UnfoldingNode other)
    {
        CheckOwner(other);
        var history = other.History;
        if (history is null || this == other) return false;
        return this is UnfoldingCondition c
            ? history.Consumers.ContainsKey(c)
            : history.LocalConfiguration.Contains((UnfoldingEvent)this);
    }

    /// <summary>Tests direct or inherited conflict.</summary>
    /// <param name="other">Another node of the same prefix.</param>
    /// <returns>True if two distinct events in the combined histories consume one condition.</returns>
    /// <remarks>This is hereditary occurrence-net conflict (Esparza, Römer and Vogler, 2002).</remarks>
    public bool IsInConflictWith(UnfoldingNode other)
    {
        CheckOwner(other);
        var a = History?.Consumers;
        var b = other.History?.Consumers;
        if (a is null || b is null || a == b) return false;
        if (a.Count > b.Count) (a, b) = (b, a);
        foreach (var pair in a)
            if (b.TryGetValue(pair.Key, out var consumer) && consumer != pair.Value) return true;
        return false;
    }

    /// <summary>Tests concurrency between conditions, events, or a condition and an event.</summary>
    /// <param name="other">Another node of the same prefix.</param>
    /// <returns>True for distinct, causally unrelated nodes that are not in conflict.</returns>
    /// <remarks>Pairwise concurrent conditions form a co-set (Esparza, Römer and Vogler, 2002).</remarks>
    public bool IsConcurrentWith(UnfoldingNode other) =>
        this != other && !IsCausalPredecessorOf(other) && !other.IsCausalPredecessorOf(this) && !IsInConflictWith(other);

    private void CheckOwner(UnfoldingNode other)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        if (_owner != other._owner) throw new ArgumentException("Nodes must belong to the same prefix.", nameof(other));
    }
}

/// <summary>Represents one token occurrence labelled by a place.</summary>
/// <remarks>In McMillan's unfolding (1995), a condition has at most one producer.</remarks>
public sealed class UnfoldingCondition : UnfoldingNode
{
    private readonly List<UnfoldingEvent> _post = new List<UnfoldingEvent>();
    internal override UnfoldingEvent? History => PreEvent;

    internal UnfoldingCondition(object owner, int id, Place place, UnfoldingEvent? producer) : base(owner, id)
    {
        Place = place;
        PreEvent = producer;
        PostEvents = _post.AsReadOnly();
    }

    internal void AddConsumer(UnfoldingEvent consumer) => _post.Add(consumer);

    /// <summary>Gets the original place carrying this token.</summary>
    public Place Place { get; }

    /// <summary>Gets the producer, or null for an initial condition.</summary>
    public UnfoldingEvent? PreEvent { get; }

    /// <summary>Gets the alternative events that consume this token.</summary>
    public IReadOnlyList<UnfoldingEvent> PostEvents { get; }
}

/// <summary>Represents an occurrence of a transition with a particular concurrent preset.</summary>
/// <remarks>Local configurations and their cuts follow McMillan (1995) and Esparza, Römer and Vogler (2002).</remarks>
public sealed class UnfoldingEvent : UnfoldingNode
{
    internal override UnfoldingEvent History => this;
    internal int TransitionIndex { get; }
    internal int Depth { get; }
    internal Dictionary<UnfoldingCondition, UnfoldingEvent> Consumers { get; } = new();

    internal UnfoldingEvent(object owner, int id, int transitionIndex, Transition transition,
        UnfoldingCondition[] inputs, UnfoldingEvent[] past, int depth, Marking marking,
        bool cutOff, UnfoldingEvent? corresponding) : base(owner, id)
    {
        TransitionIndex = transitionIndex;
        Transition = transition;
        Depth = depth;
        PreConditions = Array.AsReadOnly(inputs);
        LocalConfiguration = Array.AsReadOnly(past.Append(this).ToArray());
        LocalMarking = marking;
        IsCutOff = cutOff;
        CorrespondingEvent = corresponding;
        foreach (var e in LocalConfiguration)
            foreach (var c in e.PreConditions) Consumers.Add(c, e);
        foreach (var c in inputs) c.AddConsumer(this);
    }

    /// <summary>Gets the original transition labelling this event.</summary>
    public Transition Transition { get; }

    /// <summary>Gets the consumed conditions, in place order.</summary>
    public IReadOnlyList<UnfoldingCondition> PreConditions { get; }

    /// <summary>Gets the produced conditions, including the outputs of cut-offs.</summary>
    public IReadOnlyList<UnfoldingCondition> PostConditions { get; internal set; } = Array.Empty<UnfoldingCondition>();

    /// <summary>Gets whether a smaller configuration represents the same marking.</summary>
    public bool IsCutOff { get; }

    /// <summary>Gets the smaller representative, null for a return to the initial marking or a non-cut-off.</summary>
    public UnfoldingEvent? CorrespondingEvent { get; }

    /// <summary>Gets the causal predecessors and this event in topological order.</summary>
    public IReadOnlyList<UnfoldingEvent> LocalConfiguration { get; }

    /// <summary>Gets the number of events in the local configuration, including this event.</summary>
    public int LocalConfigurationSize => LocalConfiguration.Count;

    /// <summary>Gets the marking after firing the local configuration from the initial marking.</summary>
    public Marking LocalMarking { get; }
}

/// <summary>Represents an occurrence-net prefix and supports searches over its configurations.</summary>
/// <remarks>
/// By the completeness result of Esparza, Römer and Vogler (2002), every reachable marking has a
/// representative without cut-offs. For a truncated prefix, positive answers still have valid witnesses,
/// but negative answers do not rule out behaviour beyond the frontier.
/// </remarks>
public sealed class FiniteCompletePrefix
{
    private readonly BehaviourNetIndex _index;

    internal FiniteCompletePrefix(BehaviourNetIndex index, List<UnfoldingCondition> conditions,
        List<UnfoldingEvent> events, bool complete)
    {
        _index = index;
        Conditions = conditions.AsReadOnly();
        InitialConditions = Array.AsReadOnly(conditions.Where(c => c.PreEvent is null).ToArray());
        Events = events.AsReadOnly();
        CutOffEvents = Array.AsReadOnly(events.Where(e => e.IsCutOff).ToArray());
        IsComplete = complete;
    }

    /// <summary>Gets the conditions of the initial cut.</summary>
    public IReadOnlyList<UnfoldingCondition> InitialConditions { get; }

    /// <summary>Gets every condition, including initial and terminal conditions.</summary>
    public IReadOnlyList<UnfoldingCondition> Conditions { get; }

    /// <summary>Gets all events in adequate order.</summary>
    public IReadOnlyList<UnfoldingEvent> Events { get; }

    /// <summary>Gets the events whose causal futures were pruned.</summary>
    public IReadOnlyList<UnfoldingEvent> CutOffEvents { get; }

    /// <summary>Gets whether the queue of possible extensions was exhausted.</summary>
    public bool IsComplete { get; }

    /// <summary>Enumerates the distinct markings represented by configurations without cut-offs.</summary>
    /// <returns>Markings in depth-first configuration order, starting at the initial cut.</returns>
    /// <remarks>Enumeration can be exponential in prefix size even for independent events (McMillan, 1995).</remarks>
    public IEnumerable<Marking> ReachableMarkings() => Configurations().Select(c => c.Marking).Distinct();

    /// <summary>Searches for an exact target marking.</summary>
    /// <param name="target">The desired token counts, with omitted places empty.</param>
    /// <param name="witness">A firing sequence reaching the target, or an empty list on failure.</param>
    /// <returns>True if a configuration of this prefix reaches the target.</returns>
    /// <remarks>Search includes non-local configurations of concurrent events (McMillan, 1995).</remarks>
    public bool IsMarkingReachable(Marking target, out IReadOnlyList<Transition> witness)
    {
        if (target is null) throw new ArgumentNullException(nameof(target));
        return Search(target.Equals, out _, out witness);
    }

    /// <summary>Searches for a configuration whose cut enables no transition of the original net.</summary>
    /// <param name="deadlockMarking">The dead marking, or null if none was found.</param>
    /// <param name="witness">A firing sequence reaching that marking, or an empty list on failure.</param>
    /// <returns>True if a reachable deadlock was found.</returns>
    /// <remarks>Testing original enabling avoids mistaking a McMillan cut-off frontier for a deadlock.</remarks>
    public bool HasDeadlock(out Marking? deadlockMarking, out IReadOnlyList<Transition> witness)
    {
        bool Dead(Marking m)
        {
            var vector = _index.ToFiniteVector(m);
            for (int t = 0; t < _index.Transitions.Length; t++)
                if (_index.IsEnabledFinite(vector, t)) return false;
            return true;
        }
        return Search(Dead, out deadlockMarking, out witness);
    }

    private bool Search(Func<Marking, bool> matches, out Marking? result, out IReadOnlyList<Transition> witness)
    {
        foreach (var (marking, path) in Configurations())
        {
            if (!matches(marking)) continue;
            result = marking;
            witness = Array.AsReadOnly(path.Select(e => e.Transition).ToArray());
            return true;
        }
        result = null;
        witness = Array.Empty<Transition>();
        return false;
    }

    // IDs are topological. Increasing IDs visit each configuration once, not every linearization.
    // The private path view is valid only until the next MoveNext; Search copies it on a match.
    private IEnumerable<(Marking Marking, List<UnfoldingEvent> Path)> Configurations()
    {
        var cut = new HashSet<UnfoldingCondition>(InitialConditions);
        var path = new List<UnfoldingEvent>();
        Marking Current() => new Marking(cut.Select(c => (c.Place, 1u)));
        yield return (Current(), path);
        int next = 0;
        while (true)
        {
            if (next == Events.Count)
            {
                if (path.Count == 0) yield break;
                var last = path[path.Count - 1];
                path.RemoveAt(path.Count - 1);
                cut.ExceptWith(last.PostConditions);
                cut.UnionWith(last.PreConditions);
                next = last.Id + 1;
                continue;
            }
            var e = Events[next++];
            if (e.IsCutOff || !e.PreConditions.All(cut.Contains)) continue;
            cut.ExceptWith(e.PreConditions);
            cut.UnionWith(e.PostConditions);
            path.Add(e);
            yield return (Current(), path);
        }
    }
}

/// <summary>Builds finite complete unfolding prefixes of ordinary 1-safe Petri nets.</summary>
/// <remarks>
/// K. McMillan, “A Technique of State Space Search Based on Unfolding” (1995);
/// J. Esparza, S. Römer and W. Vogler, “An Improvement of McMillan's Unfolding Algorithm”,
/// Formal Methods in System Design 20(3), 285–310 (2002).
/// </remarks>
public static class PetriUnfolding
{
    /// <summary>Unfolds the net by taking the least possible extension in ERV adequate order.</summary>
    /// <param name="net">An ordinary place/transition net.</param>
    /// <param name="options">The initial marking and event limit, defaulting to an empty marking and no explicit limit.</param>
    /// <returns>The prefix, including cut-off events and a flag indicating whether construction finished.</returns>
    /// <exception cref="InvalidOperationException">An arc is not ordinary or a violation of 1-safeness is detected.</exception>
    /// <remarks>
    /// McMillan cut-offs exclude only causal successors. Concurrent occurrences of the same place
    /// are checked even across different local configurations. A limited prefix cannot certify safety
    /// outside the part already constructed.
    /// </remarks>
    public static FiniteCompletePrefix BuildFiniteCompletePrefix(this PetriNet net, UnfoldingOptions? options = null)
    {
        if (net is null) throw new ArgumentNullException(nameof(net));
        options ??= new UnfoldingOptions();
        if (options.MaxEvents < 0) throw new ArgumentOutOfRangeException(nameof(options.MaxEvents));
        var initial = options.InitialMarking ?? throw new ArgumentNullException(nameof(options.InitialMarking));
        if (net.Arcs.Any(a => net.Weight(a.x, a.y) != 1))
            throw new InvalidOperationException("Unfolding requires ordinary arcs of weight one.");
        if (initial.HasOmega || initial.Values.Any(pair => pair.val > 1))
            throw new InvalidOperationException("The initial marking is not 1-safe.");
        var index = new BehaviourNetIndex(net);
        // Every transition in PetriNet is incident to an arc. An empty preset therefore
        // means an unconditional producer, which can put two tokens on an output place.
        if (index.HasUnconditionallyEnabledTransition)
            throw new InvalidOperationException("An unconditional producer violates 1-safeness.");
        return new Builder(index, index.ToFiniteVector(initial)).Build(options.MaxEvents);
    }

    private sealed class Builder
    {
        private readonly object _owner = new object();
        private readonly BehaviourNetIndex _index;
        private readonly uint[] _initial;
        private readonly List<UnfoldingCondition> _conditions = new();
        private readonly List<UnfoldingEvent> _events = new();
        private readonly List<UnfoldingCondition>[] _byPlace;
        private readonly List<int>[] _outgoing;
        private readonly ExtensionHeap _possible = new();
        private readonly Dictionary<uint[], UnfoldingEvent?> _representative =
            new(BehaviourNetIndex.FiniteVectorEqualityComparer.Instance);

        internal Builder(BehaviourNetIndex index, uint[] initial)
        {
            _index = index;
            _initial = initial;
            _representative.Add(initial, null);
            _byPlace = index.Places.Select(_ => new List<UnfoldingCondition>()).ToArray();
            _outgoing = index.Places.Select(_ => new List<int>()).ToArray();
            for (int t = 0; t < index.Transitions.Length; t++)
                foreach (var (p, _) in index.Pre[t]) _outgoing[p].Add(t);
        }

        internal FiniteCompletePrefix Build(int limit)
        {
            for (int p = 0; p < _initial.Length; p++)
                if (_initial[p] != 0) AddCondition(p, null);

            while (_possible.Count > 0 && _events.Count < limit)
            {
                var extension = _possible.Pop();
                int t = extension.Transition;
                var marking = LocalMarking(extension);
                // Every predecessor is strictly smaller by size. Thus all smaller possible
                // histories have already been considered before this heap minimum.
                bool cutOff = _representative.TryGetValue(marking, out var corresponding);
                var e = new UnfoldingEvent(_owner, _events.Count, t, _index.Transitions[t],
                    extension.Inputs, extension.Past, extension.Depth, _index.ToMarking(marking), cutOff, corresponding);
                if (!cutOff) _representative.Add(marking, e);
                _events.Add(e);
                e.PostConditions = Array.AsReadOnly(_index.Post[t].Select(a => AddCondition(a.PlaceIndex, e)).ToArray());
            }
            return new FiniteCompletePrefix(_index, _conditions, _events, _possible.Count == 0);
        }

        private uint[] LocalMarking(Extension extension)
        {
            var marking = (uint[])_initial.Clone();
            void Fire(int t)
            {
                foreach (var (p, _) in _index.Pre[t]) marking[p]--;
                foreach (var (p, _) in _index.Post[t])
                    if (++marking[p] > 1) throw UnsafePlace(p);
            }
            foreach (var e in extension.Past) Fire(e.TransitionIndex);
            Fire(extension.Transition);
            return marking;
        }

        private InvalidOperationException UnsafePlace(int p) =>
            new InvalidOperationException($"Place '{_index.Places[p]}' can hold two tokens; the net is not 1-safe.");

        private UnfoldingCondition AddCondition(int p, UnfoldingEvent? producer)
        {
            var condition = new UnfoldingCondition(_owner, _conditions.Count, _index.Places[p], producer);
            if (_byPlace[p].Any(previous => previous.IsConcurrentWith(condition))) throw UnsafePlace(p);
            _conditions.Add(condition);
            _byPlace[p].Add(condition);
            if (producer?.IsCutOff != true)
                foreach (int t in _outgoing[p]) Extend(t, p, condition);
            return condition;
        }

        // The newest condition anchors the preset, so each (transition, co-set) is generated once.
        private void Extend(int t, int anchorPlace, UnfoldingCondition anchor)
        {
            var pre = _index.Pre[t];
            var inputs = new UnfoldingCondition[pre.Length];
            void Choose(int i)
            {
                if (i == inputs.Length)
                {
                    _possible.Push(new Extension(t, (UnfoldingCondition[])inputs.Clone()));
                    return;
                }
                int p = pre[i].PlaceIndex;
                if (p == anchorPlace)
                {
                    inputs[i] = anchor;
                    Choose(i + 1);
                    return;
                }
                foreach (var candidate in _byPlace[p])
                {
                    if (candidate.PreEvent?.IsCutOff == true || !anchor.IsConcurrentWith(candidate)) continue;
                    int j = 0;
                    while (j < i && (inputs[j] == anchor || inputs[j].IsConcurrentWith(candidate))) j++;
                    if (j != i) continue;
                    inputs[i] = candidate;
                    Choose(i + 1);
                }
            }
            Choose(0);
        }
    }

    // ERV first compares cardinality and sorted transition multisets, then Foata layers.
    // Each layer is itself a sorted multiset. A high separator compares a longer common-
    // prefix layer first, preserving the comparison under identical multiset additions.
    internal sealed class Extension
    {
        internal readonly int Transition;
        internal readonly UnfoldingCondition[] Inputs;
        internal readonly UnfoldingEvent[] Past;
        internal readonly int Depth;
        private readonly int[] _parikh;
        private int[]? _foata;

        internal Extension(int transition, UnfoldingCondition[] inputs)
        {
            Transition = transition;
            Inputs = inputs;
            Past = inputs.Where(c => c.PreEvent is not null)
                .SelectMany(c => c.PreEvent!.LocalConfiguration)
                .Distinct().OrderBy(e => e.Id).ToArray();
            Depth = Past.Length == 0 ? 1 : 1 + Past.Max(e => e.Depth);
            _parikh = Past.Select(e => e.TransitionIndex).Append(transition).OrderBy(t => t).ToArray();
        }

        private int[] Foata => _foata ??= Past.GroupBy(e => e.Depth).OrderBy(layer => layer.Key)
            .SelectMany(layer => layer.Select(e => e.TransitionIndex).OrderBy(t => t).Append(int.MaxValue))
            .Append(Transition).Append(int.MaxValue).ToArray();

        internal bool LessThan(Extension other)
        {
            if (Past.Length != other.Past.Length) return Past.Length < other.Past.Length;
            int comparison = _parikh.AsSpan().SequenceCompareTo(other._parikh.AsSpan());
            if (comparison != 0) return comparison < 0;
            return Foata.AsSpan().SequenceCompareTo(other.Foata.AsSpan()) < 0;
        }
    }

    // Binary min-heap, also available on netstandard2.1.
    internal sealed class ExtensionHeap
    {
        private readonly List<Extension> _items = new();
        internal int Count => _items.Count;

        internal void Push(Extension item)
        {
            int child = Count;
            _items.Add(item);
            while (child > 0)
            {
                int parent = (child - 1) / 2;
                if (!item.LessThan(_items[parent])) break;
                _items[child] = _items[parent];
                child = parent;
            }
            _items[child] = item;
        }

        internal Extension Pop()
        {
            var first = _items[0];
            var last = _items[Count - 1];
            _items.RemoveAt(Count - 1);
            if (Count == 0) return first;
            int parent = 0;
            while (parent < Count / 2)
            {
                int child = 2 * parent + 1;
                if (child + 1 < Count && _items[child + 1].LessThan(_items[child])) child++;
                if (!_items[child].LessThan(last)) break;
                _items[parent] = _items[child];
                parent = child;
            }
            _items[parent] = last;
            return first;
        }
    }
}
