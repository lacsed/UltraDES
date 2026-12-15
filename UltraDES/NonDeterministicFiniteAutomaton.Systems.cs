#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES;

partial class NondeterministicFiniteAutomaton :
    IFiniteTransitionSystem<AbstractState, AbstractEvent>,
    IDiscreteEventSystem<AbstractState>
{
    private sealed class SystemsNfaIndex
    {
        public readonly Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState[]>> Adjacency;
        public readonly Dictionary<AbstractState, AbstractEvent[]> EnabledByState;
        public readonly AbstractState[] States;
        public readonly AbstractEvent[] Alphabet;
        public readonly (AbstractState Source, AbstractEvent Label, AbstractState Target)[] Edges;

        public SystemsNfaIndex(NondeterministicFiniteAutomaton nfa)
        {
            var transitions = nfa.Transitions ?? throw new InvalidOperationException("NFA transitions sequence is null.");
            var adjBuilder = new Dictionary<AbstractState, Dictionary<AbstractEvent, List<AbstractState>>>();
            var adjSeen = new Dictionary<AbstractState, Dictionary<AbstractEvent, HashSet<AbstractState>>>();
            var stateSet = new HashSet<AbstractState>();
            var stateList = new List<AbstractState>();
            var eventSet = new HashSet<AbstractEvent>();
            var eventList = new List<AbstractEvent>();
            var edgeList = new List<(AbstractState, AbstractEvent, AbstractState)>();

            void AddState(AbstractState s)
            {
                if (stateSet.Add(s)) stateList.Add(s);
            }

            if (nfa.InitialState is not null)
                AddState(nfa.InitialState);

            foreach (var t in transitions)
            {
                AddState(t.Origin);
                AddState(t.Destination);
                if (eventSet.Add(t.Trigger)) eventList.Add(t.Trigger);

                if (!adjSeen.TryGetValue(t.Origin, out var seenByEvent))
                {
                    seenByEvent = new Dictionary<AbstractEvent, HashSet<AbstractState>>();
                    adjSeen[t.Origin] = seenByEvent;
                    adjBuilder[t.Origin] = new Dictionary<AbstractEvent, List<AbstractState>>();
                }

                if (!seenByEvent.TryGetValue(t.Trigger, out var dstSet))
                {
                    dstSet = new HashSet<AbstractState>();
                    seenByEvent[t.Trigger] = dstSet;
                    adjBuilder[t.Origin][t.Trigger] = new List<AbstractState>();
                }

                if (dstSet.Add(t.Destination))
                {
                    adjBuilder[t.Origin][t.Trigger].Add(t.Destination);
                    edgeList.Add((t.Origin, t.Trigger, t.Destination));
                }
            }

            Adjacency = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState[]>>(adjBuilder.Count);
            EnabledByState = new Dictionary<AbstractState, AbstractEvent[]>(adjBuilder.Count);
            foreach (var kv in adjBuilder)
            {
                var inner = new Dictionary<AbstractEvent, AbstractState[]>(kv.Value.Count);
                var enabled = new AbstractEvent[kv.Value.Count];
                var idx = 0;
                foreach (var ekv in kv.Value)
                {
                    inner[ekv.Key] = ekv.Value.ToArray();
                    enabled[idx++] = ekv.Key;
                }
                Adjacency[kv.Key] = inner;
                EnabledByState[kv.Key] = enabled;
            }

            States = stateList.ToArray();
            Alphabet = eventList.ToArray();
            Edges = edgeList.ToArray();
        }
    }

    [NonSerialized]
    private volatile SystemsNfaIndex? _systemsIndex;

    private SystemsNfaIndex GetSystemsIndex()
    {
        var idx = _systemsIndex;
        if (idx is not null) return idx;
        idx = new SystemsNfaIndex(this);
        _systemsIndex = idx;
        return idx;
    }

    /// <summary>
    /// Starts an immutable set-valued <see cref="SetRun{TState, TLabel}"/> positioned at the epsilon-closure of
    /// <see cref="InitialState"/>.
    /// </summary>
    /// <returns>A set-valued run positioned at the initial state estimate.</returns>
    public SetRun<AbstractState, AbstractEvent> Start() =>
        Run.FromSet<AbstractState, AbstractEvent>(this);

    /// <summary>
    /// Starts a set-valued <see cref="SetRun{TState, TLabel}"/> at <paramref name="automaton"/>'s initial state
    /// estimate and applies <paramref name="e"/>.
    /// </summary>
    /// <param name="automaton">The nondeterministic automaton. Must not be <see langword="null"/>.</param>
    /// <param name="e">The event to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting set-valued run (epsilon-closed).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="e"/> is <see langword="null"/>.</exception>
    public static SetRun<AbstractState, AbstractEvent> operator |(NondeterministicFiniteAutomaton automaton, AbstractEvent e)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return automaton.Start().Then(e);
    }

    /// <summary>
    /// Starts a set-valued <see cref="SetRun{TState, TLabel}"/> at <paramref name="automaton"/>'s initial state
    /// estimate and applies <paramref name="events"/>.
    /// </summary>
    /// <param name="automaton">The nondeterministic automaton. Must not be <see langword="null"/>.</param>
    /// <param name="events">The sequence of events to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting set-valued run (epsilon-closed).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="events"/> is <see langword="null"/>.</exception>
    public static SetRun<AbstractState, AbstractEvent> operator |(NondeterministicFiniteAutomaton automaton, IEnumerable<AbstractEvent> events)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return automaton.Start().Then(events);
    }

    // Explicit interface implementations for UltraDES.Systems interfaces.

    string ILabelledTransitionSystem<AbstractState, AbstractEvent>.Name => Name ?? string.Empty;

    IEnumerable<AbstractState> ILabelledTransitionSystem<AbstractState, AbstractEvent>.InitialStates
    {
        get
        {
            if (InitialState is not null)
                yield return InitialState;
        }
    }

    IEnumerable<AbstractEvent> ITransitionRelation<AbstractState, AbstractEvent>.Alphabet =>
        GetSystemsIndex().Alphabet;

    IEnumerable<AbstractEvent> ITransitionRelation<AbstractState, AbstractEvent>.Enabled(AbstractState state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return GetSystemsIndex().EnabledByState.TryGetValue(state, out var enabled)
            ? enabled
            : Array.Empty<AbstractEvent>();
    }

    IEnumerable<AbstractState> ITransitionRelation<AbstractState, AbstractEvent>.Successors(AbstractState state, AbstractEvent label)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        if (label is null) throw new ArgumentNullException(nameof(label));
        return GetSystemsIndex().Adjacency.TryGetValue(state, out var byEvent) &&
               byEvent.TryGetValue(label, out var targets)
            ? targets
            : Array.Empty<AbstractState>();
    }

    bool ILabelledTransitionSystem<AbstractState, AbstractEvent>.IsMarked(AbstractState state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return state.IsMarked;
    }

    IEnumerable<AbstractState> IFiniteTransitionSystem<AbstractState, AbstractEvent>.States =>
        GetSystemsIndex().States;

    IEnumerable<(AbstractState Source, AbstractEvent Label, AbstractState Target)> IFiniteTransitionSystem<AbstractState, AbstractEvent>.Edges =>
        GetSystemsIndex().Edges;
}
