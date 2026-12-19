using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Shares the indexed construction path used by the public constructors.
    /// </summary>
    internal static DeterministicFiniteAutomaton FromTransitionList(IReadOnlyList<Transition> transitions,
        AbstractState initial, string name, IEnumerable<AbstractEvent> alphabet) =>
        new(transitions, initial, name, alphabet);

    private void InitializeIndexed(IEnumerable<Transition> transitions, AbstractState initial,
        IEnumerable<AbstractEvent> alphabet)
    {
        if (transitions == null) throw new ArgumentNullException(nameof(transitions));
        var states = new List<AbstractState>();
        var stateIndex = new Dictionary<AbstractState, int>();
        int Index(AbstractState state)
        {
            if (stateIndex.TryGetValue(state, out var id)) return id;
            stateIndex.Add(state, states.Count);
            states.Add(state);
            return states.Count - 1;
        }

        // Bucket by event so even reverse-ordered input appends to the backend's sorted rows.
        var edges = new Dictionary<AbstractEvent, List<(int From, int To)>>();
        var events = new List<AbstractEvent>();
        foreach (var t in transitions)
        {
            if (!edges.TryGetValue(t.Trigger, out var bucket))
            {
                events.Add(t.Trigger);
                edges.Add(t.Trigger, bucket = new List<(int, int)>());
            }
            bucket.Add((Index(t.Origin), Index(t.Destination)));
        }
        if (alphabet != null)
            foreach (var e in alphabet)
                if (edges.TryAdd(e, null)) events.Add(e);

        var first = Index(initial);
        (states[0], states[first]) = (states[first], states[0]);
        int Remap(int i) => i == first ? 0 : i == 0 ? first : i;
        _statesList.Add(states.ToArray());
        Size = states.Count;
        _maxSize[0] = (1 << MinNumOfBits(states.Count)) - 1;
        _tupleSize = 1;
        _eventsUnion = events.Where(e => !e.IsControllable).Concat(events.Where(e => e.IsControllable)).ToArray();
        _eventsList.Add(Enumerable.Repeat(true, events.Count).ToArray());
        var matrix = new AdjacencyMatrix(states.Count, events.Count);
        for (var e = 0; e < _eventsUnion.Length; ++e)
        {
            var bucket = edges[_eventsUnion[e]];
            if (bucket == null) continue;
            foreach (var (from, to) in bucket) matrix.Add(Remap(from), e, Remap(to));
        }
        _adjacencyList.Add(matrix);
    }
}
