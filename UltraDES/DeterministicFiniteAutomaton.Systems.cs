#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES;

partial class DeterministicFiniteAutomaton :
    IDeterministicTransitionSystem<AbstractState, AbstractEvent>,
    IFiniteTransitionSystem<AbstractState, AbstractEvent>,
    IDiscreteEventSystem<AbstractState>
{
    private sealed class SystemsDfaLookupCache
    {
        public readonly int ComponentCount;
        public readonly AbstractState[]? FirstStatesArray;
        public readonly AbstractState? FirstState0;
        public readonly AbstractEvent[] EventsUnionRef;
        public readonly Dictionary<StatesTuple, bool>? ValidStatesRef;
        public readonly Dictionary<AbstractState, int>[] StateMaps;
        public readonly Dictionary<AbstractEvent, int> EventMap;

        public SystemsDfaLookupCache(
            int componentCount,
            AbstractState[]? firstStatesArray,
            AbstractState? firstState0,
            AbstractEvent[] eventsUnion,
            Dictionary<StatesTuple, bool>? validStates,
            Dictionary<AbstractState, int>[] stateMaps,
            Dictionary<AbstractEvent, int> eventMap)
        {
            ComponentCount = componentCount;
            FirstStatesArray = firstStatesArray;
            FirstState0 = firstState0;
            EventsUnionRef = eventsUnion;
            ValidStatesRef = validStates;
            StateMaps = stateMaps;
            EventMap = eventMap;
        }
    }

    [NonSerialized]
    private volatile SystemsDfaLookupCache? _systemsLookupCache;

    private SystemsDfaLookupCache GetSystemsLookupCache()
    {
        var n = _statesList.Count;
        var firstArray = n > 0 ? _statesList[0] : null;
        var firstState0 = firstArray is not null && firstArray.Length > 0 ? firstArray[0] : null;
        var eventsUnion = _eventsUnion;
        var validStates = _validStates;

        var cached = _systemsLookupCache;
        if (cached is not null &&
            cached.ComponentCount == n &&
            ReferenceEquals(cached.FirstStatesArray, firstArray) &&
            ReferenceEquals(cached.FirstState0, firstState0) &&
            ReferenceEquals(cached.EventsUnionRef, eventsUnion) &&
            ReferenceEquals(cached.ValidStatesRef, validStates))
        {
            return cached;
        }

        var stateMaps = new Dictionary<AbstractState, int>[n];
        for (var i = 0; i < n; i++)
        {
            var arr = _statesList[i];
            var map = new Dictionary<AbstractState, int>(arr.Length);
            for (var j = 0; j < arr.Length; j++)
                map[arr[j]] = j;
            stateMaps[i] = map;
        }

        var eventMap = new Dictionary<AbstractEvent, int>(eventsUnion.Length);
        for (var k = 0; k < eventsUnion.Length; k++)
            eventMap[eventsUnion[k]] = k;

        var created = new SystemsDfaLookupCache(n, firstArray, firstState0, eventsUnion, validStates, stateMaps, eventMap);
        _systemsLookupCache = created;
        return created;
    }

    private bool TryResolveStateIndices(AbstractState state, SystemsDfaLookupCache cache, out int[] pos)
    {
        var n = cache.ComponentCount;
        if (n == 0 || IsEmpty())
        {
            pos = Array.Empty<int>();
            return false;
        }

        pos = new int[n];
        if (n == 1)
        {
            if (!cache.StateMaps[0].TryGetValue(state, out pos[0]))
            {
                if (state is not CompoundState cp || !cache.StateMaps[0].TryGetValue(cp.Join(), out pos[0]))
                    return false;
            }
        }
        else
        {
            if (state is not CompoundState cp || cp.S.Length != n)
                return false;

            for (var i = 0; i < n; i++)
            {
                if (!cache.StateMaps[i].TryGetValue(cp.S[i], out pos[i]))
                    return false;
            }
        }

        if (_validStates is not null && !_validStates.ContainsKey(new StatesTuple(pos, _bits, _tupleSize)))
            return false;

        return true;
    }

    /// <summary>
    /// Attempts to take a single deterministic transition <c>δ(state, e)</c> using the cached indexed
    /// representation of this automaton.
    /// </summary>
    /// <param name="state">The source state. Must not be <see langword="null"/>.</param>
    /// <param name="e">The event to apply. Must not be <see langword="null"/>.</param>
    /// <param name="next">
    /// When this method returns <see langword="true"/>, the successor state; otherwise <see langword="null"/>.
    /// </param>
    /// <returns><see langword="true"/> if <paramref name="state"/> belongs to this automaton and <paramref name="e"/> is enabled at it; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="state"/> or <paramref name="e"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// Lazily builds and caches per-component state-index and event-index maps in O(sum_i |Q_i| + |Σ|) time (without
    /// enumerating any Cartesian product). Subsequent lookups run in O(n) time where n is the number of components
    /// (O(1) for single-component automata), unlike <see cref="TransitionFunction"/> which rebuilds dictionaries on
    /// every property access.
    /// </remarks>
    public bool TryStep(AbstractState state, AbstractEvent e, [MaybeNullWhen(false)] out AbstractState next)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        if (e is null) throw new ArgumentNullException(nameof(e));

        if (IsEmpty())
        {
            next = null;
            return false;
        }

        var cache = GetSystemsLookupCache();
        if (!cache.EventMap.TryGetValue(e, out var eventIdx))
        {
            next = null;
            return false;
        }

        if (!TryResolveStateIndices(state, cache, out var pos))
        {
            next = null;
            return false;
        }

        var n = cache.ComponentCount;
        for (var i = 0; i < n; i++)
        {
            if (!_eventsList[i][eventIdx]) continue;
            if (!_adjacencyList[i].TryGet(pos[i], eventIdx, out var dest))
            {
                next = null;
                return false;
            }
            pos[i] = dest;
        }

        if (_validStates is not null && !_validStates.ContainsKey(new StatesTuple(pos, _bits, _tupleSize)))
        {
            next = null;
            return false;
        }

        next = n == 1 ? _statesList[0][pos[0]] : ComposeState(pos);
        return true;
    }

    /// <summary>
    /// Returns the active event set <c>Γ(state)</c>: every event for which a transition is defined at
    /// <paramref name="state"/>.
    /// </summary>
    /// <param name="state">The state to inspect. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// The events enabled at <paramref name="state"/>, or an empty sequence if the automaton is empty or
    /// <paramref name="state"/> does not belong to it.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// For single-component automata, reads the outgoing adjacency row directly in O(out-degree(state)) time; for
    /// multi-component automata, checks enabled synchronized events in O(|Σ| · n) time.
    /// </remarks>
    public IEnumerable<AbstractEvent> EnabledEvents(AbstractState state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return EnabledEventsIterator(state);
    }

    private IEnumerable<AbstractEvent> EnabledEventsIterator(AbstractState state)
    {
        if (IsEmpty()) yield break;

        var cache = GetSystemsLookupCache();
        if (!TryResolveStateIndices(state, cache, out var pos)) yield break;

        var n = cache.ComponentCount;
        if (n == 1)
        {
            var outgoing = _adjacencyList[0][pos[0]];
            if (_validStates is null)
            {
                for (var i = 0; i < outgoing.Count; i++)
                    yield return _eventsUnion[outgoing[i].e];
            }
            else
            {
                var nextPos = new int[1];
                for (var i = 0; i < outgoing.Count; i++)
                {
                    var (e, dest) = outgoing[i];
                    nextPos[0] = dest;
                    if (_validStates.ContainsKey(new StatesTuple(nextPos, _bits, _tupleSize)))
                        yield return _eventsUnion[e];
                }
            }
            yield break;
        }

        var nextArr = new int[n];
        for (var e = 0; e < _eventsUnion.Length; e++)
        {
            var defined = true;
            for (var i = 0; i < n; i++)
            {
                if (!_eventsList[i][e])
                {
                    nextArr[i] = pos[i];
                }
                else if (_adjacencyList[i].TryGet(pos[i], e, out var dest))
                {
                    nextArr[i] = dest;
                }
                else
                {
                    defined = false;
                    break;
                }
            }

            if (!defined) continue;
            if (_validStates is not null && !_validStates.ContainsKey(new StatesTuple(nextArr, _bits, _tupleSize)))
                continue;

            yield return _eventsUnion[e];
        }
    }

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> positioned at <see cref="InitialState"/>.
    /// </summary>
    /// <returns>A run positioned at <see cref="InitialState"/> with an empty trace.</returns>
    /// <exception cref="InvalidOperationException">Thrown when this automaton is empty (<see cref="Size"/> is 0).</exception>
    public Run<AbstractState, AbstractEvent> Start() => Run.From<AbstractState, AbstractEvent>(this);

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> positioned at <paramref name="state"/>.
    /// </summary>
    /// <param name="state">The starting state. Must not be <see langword="null"/>.</param>
    /// <returns>A run positioned at <paramref name="state"/> with an empty trace.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <see langword="null"/>.</exception>
    public Run<AbstractState, AbstractEvent> StartAt(AbstractState state) =>
        Run.From<AbstractState, AbstractEvent>(this, state);

    /// <summary>
    /// Strictly executes <paramref name="events"/> starting from <see cref="InitialState"/> and returns the final
    /// state.
    /// </summary>
    /// <param name="events">The sequence of events to execute. Must not be <see langword="null"/>.</param>
    /// <returns>The state reached after executing all events.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="events"/> is <see langword="null"/> or contains a <see langword="null"/> event.</exception>
    /// <exception cref="InvalidOperationException">Thrown when this automaton is empty.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any event in <paramref name="events"/> is not defined at the current state.</exception>
    public AbstractState Execute(IEnumerable<AbstractEvent> events)
    {
        if (events is null) throw new ArgumentNullException(nameof(events));
        var current = InitialState ?? throw new InvalidOperationException("The automaton is empty and has no initial state.");
        foreach (var e in events)
        {
            if (e is null) throw new ArgumentNullException(nameof(events), "Event sequence contains a null element.");
            if (!TryStep(current, e, out var next))
                throw new UndefinedTransitionException(current, e);
            current = next;
        }
        return current;
    }

    /// <summary>
    /// Strictly executes <paramref name="events"/> starting from <see cref="InitialState"/> and returns the final
    /// state.
    /// </summary>
    /// <param name="events">The events to execute. Must not be <see langword="null"/>.</param>
    /// <returns>The state reached after executing all events.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="events"/> is <see langword="null"/> or contains a <see langword="null"/> event.</exception>
    /// <exception cref="InvalidOperationException">Thrown when this automaton is empty.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any event in <paramref name="events"/> is not defined at the current state.</exception>
    public AbstractState Execute(params AbstractEvent[] events) => Execute((IEnumerable<AbstractEvent>)events);

    /// <summary>
    /// Attempts to execute <paramref name="events"/> starting from <see cref="InitialState"/> without throwing on
    /// undefined transitions.
    /// </summary>
    /// <param name="events">The sequence of events to execute. Must not be <see langword="null"/>.</param>
    /// <param name="finalState">
    /// When this method returns <see langword="true"/>, the state reached after all events; otherwise <see langword="null"/>.
    /// </param>
    /// <returns><see langword="true"/> if this automaton is non-empty and every event in <paramref name="events"/> was defined; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="events"/> is <see langword="null"/> or contains a <see langword="null"/> event.</exception>
    public bool TryExecute(IEnumerable<AbstractEvent> events, [MaybeNullWhen(false)] out AbstractState finalState)
    {
        if (events is null) throw new ArgumentNullException(nameof(events));
        var current = InitialState;
        if (current is null)
        {
            finalState = null;
            return false;
        }

        foreach (var e in events)
        {
            if (e is null) throw new ArgumentNullException(nameof(events), "Event sequence contains a null element.");
            if (!TryStep(current, e, out var next))
            {
                finalState = null;
                return false;
            }
            current = next;
        }

        finalState = current;
        return true;
    }

    /// <summary>
    /// Starts a lenient <see cref="Run{TState, TLabel}"/> at <paramref name="automaton"/>'s initial state and applies
    /// <paramref name="e"/>.
    /// </summary>
    /// <param name="automaton">The automaton to execute. Must not be <see langword="null"/>.</param>
    /// <param name="e">The event to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting run (stuck if <paramref name="e"/> is undefined at <see cref="InitialState"/>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="e"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="automaton"/> is empty.</exception>
    public static Run<AbstractState, AbstractEvent> operator |(DeterministicFiniteAutomaton automaton, AbstractEvent e)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return automaton.Start().Then(e);
    }

    /// <summary>
    /// Starts a lenient <see cref="Run{TState, TLabel}"/> at <paramref name="automaton"/>'s initial state and applies
    /// <paramref name="events"/>.
    /// </summary>
    /// <param name="automaton">The automaton to execute. Must not be <see langword="null"/>.</param>
    /// <param name="events">The sequence of events to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting run.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="events"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="automaton"/> is empty.</exception>
    public static Run<AbstractState, AbstractEvent> operator |(DeterministicFiniteAutomaton automaton, IEnumerable<AbstractEvent> events)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return automaton.Start().Then(events);
    }

    /// <summary>
    /// Starts a strict <see cref="Run{TState, TLabel}"/> at <paramref name="automaton"/>'s initial state and applies
    /// <paramref name="e"/>.
    /// </summary>
    /// <param name="automaton">The automaton to execute. Must not be <see langword="null"/>.</param>
    /// <param name="e">The event to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting run.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="e"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="automaton"/> is empty.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when <paramref name="e"/> is not defined at <see cref="InitialState"/>.</exception>
    public static Run<AbstractState, AbstractEvent> operator >>(DeterministicFiniteAutomaton automaton, AbstractEvent e)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return automaton.Start().Step(e);
    }

    /// <summary>
    /// Starts a strict <see cref="Run{TState, TLabel}"/> at <paramref name="automaton"/>'s initial state and applies
    /// <paramref name="events"/>.
    /// </summary>
    /// <param name="automaton">The automaton to execute. Must not be <see langword="null"/>.</param>
    /// <param name="events">The sequence of events to apply. Must not be <see langword="null"/>.</param>
    /// <returns>The resulting run.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="events"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="automaton"/> is empty.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any event in <paramref name="events"/> is not defined.</exception>
    public static Run<AbstractState, AbstractEvent> operator >>(DeterministicFiniteAutomaton automaton, IEnumerable<AbstractEvent> events)
    {
        if (automaton is null) throw new ArgumentNullException(nameof(automaton));
        return automaton.Start().Step(events);
    }

    // Explicit interface implementations for UltraDES.Systems interfaces.

    string ILabelledTransitionSystem<AbstractState, AbstractEvent>.Name => Name ?? string.Empty;

    AbstractState IDeterministicTransitionSystem<AbstractState, AbstractEvent>.InitialState =>
        InitialState ?? throw new InvalidOperationException("The automaton is empty and has no initial state.");

    IEnumerable<AbstractState> ILabelledTransitionSystem<AbstractState, AbstractEvent>.InitialStates
    {
        get
        {
            var init = InitialState;
            if (init is not null)
                yield return init;
        }
    }

    IEnumerable<AbstractEvent> ITransitionRelation<AbstractState, AbstractEvent>.Alphabet => _eventsUnion;

    IEnumerable<AbstractEvent> ITransitionRelation<AbstractState, AbstractEvent>.Enabled(AbstractState state) =>
        EnabledEvents(state);

    IEnumerable<AbstractState> ITransitionRelation<AbstractState, AbstractEvent>.Successors(AbstractState state, AbstractEvent label)
    {
        if (TryStep(state, label, out var next))
            yield return next;
    }

    bool ILabelledTransitionSystem<AbstractState, AbstractEvent>.IsMarked(AbstractState state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return state.IsMarked;
    }

    IEnumerable<AbstractState> IFiniteTransitionSystem<AbstractState, AbstractEvent>.States => States;

    IEnumerable<(AbstractState Source, AbstractEvent Label, AbstractState Target)> IFiniteTransitionSystem<AbstractState, AbstractEvent>.Edges =>
        Transitions.Select(static t => (t.Origin, t.Trigger, t.Destination));
}
