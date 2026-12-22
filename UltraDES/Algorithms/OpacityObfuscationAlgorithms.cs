using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Utility constraints that a shuffle-and-deletion opacity enforcer must preserve for the legitimate receiver.
/// </summary>
/// <remarks>
/// <para>
/// Based on R. J. Barcelos and J. C. Basilio, "Ensuring utility while enforcing current-state opacity",
/// <em>IFAC-PapersOnLine</em> 56(2), 4595-4600, 2023. doi:10.1016/j.ifacol.2023.10.962.
/// </para>
/// <para>
/// Whenever the true observable state estimate of the plant is contained in a utility state set <c>U</c>,
/// the obfuscated estimate observed by the receiver must also be contained in <c>U</c>, ensuring unambiguous
/// identification of utility states while current-state opacity conceals secret states. Any event listed in
/// <see cref="CriticalEvents"/> cannot be deleted by the enforcer.
/// </para>
/// </remarks>
public sealed class ShuffleDeletionUtilitySpec
{
    /// <summary>
    /// Creates a utility specification from utility state sets and/or critical non-deletable events.
    /// </summary>
    /// <param name="utilityStateSets">
    /// Optional collection of utility state subsets <c>U_j &lt;= X</c> that must remain unambiguously
    /// identifiable from the obfuscated output stream. May be <c>null</c> or empty.
    /// </param>
    /// <param name="criticalEvents">
    /// Optional collection of observable events that the enforcer is forbidden to delete. May be <c>null</c> or empty.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when a utility state set is <c>null</c> or contains a <c>null</c> state, or when
    /// <paramref name="criticalEvents"/> contains <c>null</c>.
    /// </exception>
    public ShuffleDeletionUtilitySpec(
        IEnumerable<IEnumerable<AbstractState>> utilityStateSets = null,
        IEnumerable<AbstractEvent> criticalEvents = null)
    {
        var sets = new List<IReadOnlyCollection<AbstractState>>();
        if (utilityStateSets != null)
        {
            foreach (var set in utilityStateSets)
            {
                if (set == null)
                    throw new ArgumentException("Utility state sets cannot contain null.", nameof(utilityStateSets));
                var copy = new HashSet<AbstractState>();
                foreach (var s in set)
                {
                    if (s == null)
                        throw new ArgumentException("Utility state set cannot contain a null state.", nameof(utilityStateSets));
                    copy.Add(s);
                }
                if (copy.Count > 0)
                    sets.Add(Array.AsReadOnly(copy.ToArray()));
            }
        }

        var crit = new HashSet<AbstractEvent>();
        if (criticalEvents != null)
        {
            foreach (var e in criticalEvents)
            {
                if (e == null)
                    throw new ArgumentException("Critical events cannot contain null.", nameof(criticalEvents));
                crit.Add(e);
            }
        }

        UtilityStateSets = sets.AsReadOnly();
        CriticalEvents = Array.AsReadOnly(crit.ToArray());
    }

    /// <summary>Gets the utility state subsets that must remain unambiguously identifiable.</summary>
    public IReadOnlyList<IReadOnlyCollection<AbstractState>> UtilityStateSets { get; }

    /// <summary>Gets the critical observable events that cannot be deleted.</summary>
    public IReadOnlyCollection<AbstractEvent> CriticalEvents { get; }
}

/// <summary>
/// Configuration options for synthesizing a shuffle-and-deletion current-state opacity enforcer.
/// </summary>
public sealed class ShuffleDeletionEnforcerOptions
{
    /// <summary>
    /// Gets or sets the maximum number of observable events that may be held in the shuffle buffer at once.
    /// Defaults to <c>1</c>. Set to <c>0</c> to disable buffering/shuffling.
    /// </summary>
    public int MaxBufferSize { get; set; } = 1;

    /// <summary>
    /// Gets or sets whether the enforcer is allowed to buffer and reorder (shuffle) observable events.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool AllowShuffle { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the enforcer is allowed to delete (erase) observable events.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool AllowDeletion { get; set; } = true;

    /// <summary>
    /// Gets or sets the subset of observable events eligible for deletion, or <c>null</c> to allow deleting
    /// any observable event not listed in <see cref="ShuffleDeletionUtilitySpec.CriticalEvents"/>.
    /// </summary>
    public IEnumerable<AbstractEvent> DeletableEvents { get; set; }

    /// <summary>
    /// Gets or sets optional utility constraints to preserve alongside current-state opacity.
    /// </summary>
    public ShuffleDeletionUtilitySpec Utility { get; set; }

    /// <summary>
    /// Gets or sets an upper bound on the number of explored game states before aborting synthesis.
    /// Defaults to <c>50000</c>.
    /// </summary>
    public int MaxGameStates { get; set; } = 50000;
}

/// <summary>
/// Describes a single observable step executed by a <see cref="ShuffleDeletionOpacityEnforcer"/>.
/// </summary>
public sealed class ShuffleDeletionStep
{
    internal ShuffleDeletionStep(
        AbstractEvent inputEvent,
        IReadOnlyList<AbstractEvent> emittedEvents,
        IReadOnlyList<AbstractEvent> bufferAfter,
        bool wasDeleted,
        bool wasBuffered)
    {
        InputEvent = inputEvent;
        EmittedEvents = emittedEvents;
        BufferAfter = bufferAfter;
        WasDeleted = wasDeleted;
        WasBuffered = wasBuffered;
    }

    /// <summary>Gets the observable event produced by the plant.</summary>
    public AbstractEvent InputEvent { get; }

    /// <summary>Gets the sequence of observable events emitted to the public channel at this step.</summary>
    public IReadOnlyList<AbstractEvent> EmittedEvents { get; }

    /// <summary>Gets the multiset of events remaining in the shuffle buffer after this step.</summary>
    public IReadOnlyList<AbstractEvent> BufferAfter { get; }

    /// <summary>Gets whether <see cref="InputEvent"/> was deleted rather than emitted or buffered.</summary>
    public bool WasDeleted { get; }

    /// <summary>Gets whether <see cref="InputEvent"/> was held in the buffer instead of being emitted immediately.</summary>
    public bool WasBuffered { get; }
}

/// <summary>
/// A deterministic transducer that enforces current-state opacity (and optional utility constraints)
/// by buffering/shuffling and deleting observable events.
/// </summary>
/// <remarks>
/// Implements the opacity-enforcer framework of R. J. Barcelos and J. C. Basilio,
/// <em>Automatica</em> 133, 109836 (2021) and <em>IFAC-PapersOnLine</em> 56(2), 4595-4600 (2023).
/// </remarks>
public sealed class ShuffleDeletionOpacityEnforcer
{
    internal readonly struct ActionRecord
    {
        public readonly int NextState;
        public readonly AbstractEvent[] Emitted;
        public readonly AbstractEvent[] BufferAfter;
        public readonly bool WasDeleted;
        public readonly bool WasBuffered;

        public ActionRecord(int nextState, AbstractEvent[] emitted, AbstractEvent[] bufferAfter, bool wasDeleted, bool wasBuffered)
        {
            NextState = nextState;
            Emitted = emitted;
            BufferAfter = bufferAfter;
            WasDeleted = wasDeleted;
            WasBuffered = wasBuffered;
        }
    }

    private readonly HashSet<AbstractEvent> _observableEvents;
    private readonly Dictionary<(int State, AbstractEvent Input), ActionRecord> _policy;
    private readonly OpacityObfuscationAlgorithms.IndexedObserver _observer;
    private readonly bool[,] _inUtility;
    private readonly int _utilityCount;

    internal ShuffleDeletionOpacityEnforcer(
        DFA enforcerAutomaton,
        int allEnforcementStateCount,
        int maxBufferUsed,
        bool usesDeletions,
        bool usesShuffles,
        HashSet<AbstractEvent> observableEvents,
        Dictionary<(int State, AbstractEvent Input), ActionRecord> policy,
        OpacityObfuscationAlgorithms.IndexedObserver observer,
        bool[,] inUtility,
        int utilityCount)
    {
        EnforcerAutomaton = enforcerAutomaton;
        AllEnforcementStateCount = allEnforcementStateCount;
        MaxBufferUsed = maxBufferUsed;
        UsesDeletions = usesDeletions;
        UsesShuffles = usesShuffles;
        _observableEvents = observableEvents;
        _policy = policy;
        _observer = observer;
        _inUtility = inUtility;
        _utilityCount = utilityCount;
    }

    /// <summary>Gets the deterministic automaton encoding the extracted enforcer state transitions over observable events.</summary>
    public DFA EnforcerAutomaton { get; }

    /// <summary>Gets the number of winning plant states in the all-enforcement game structure.</summary>
    public int AllEnforcementStateCount { get; }

    /// <summary>Gets the maximum buffer occupancy reached by the extracted deterministic policy.</summary>
    public int MaxBufferUsed { get; }

    /// <summary>Gets whether the extracted deterministic policy uses at least one event deletion.</summary>
    public bool UsesDeletions { get; }

    /// <summary>Gets whether the extracted deterministic policy buffers or reorders at least one event.</summary>
    public bool UsesShuffles { get; }

    /// <summary>
    /// Simulates the enforcer on a plant event trace and returns the obfuscated observable event stream.
    /// </summary>
    /// <param name="plantTrace">Sequence of events generated by the plant (unobservable events are ignored).</param>
    /// <returns>The observable event sequence emitted to the public channel.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when an observable event in <paramref name="plantTrace"/> is not feasible at the current enforcer state.
    /// </exception>
    public IReadOnlyList<AbstractEvent> Apply(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var output = new List<AbstractEvent>();
        foreach (var step in Simulate(plantTrace))
            output.AddRange(step.EmittedEvents);
        return output.AsReadOnly();
    }

    /// <summary>
    /// Simulates the enforcer step-by-step on a plant event trace, returning detailed actions for each observable event.
    /// </summary>
    /// <param name="plantTrace">Sequence of events generated by the plant (unobservable events are skipped).</param>
    /// <returns>One <see cref="ShuffleDeletionStep"/> per observable event in <paramref name="plantTrace"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when an observable event in <paramref name="plantTrace"/> is not defined at the current enforcer state.
    /// </exception>
    public IReadOnlyList<ShuffleDeletionStep> Simulate(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var steps = new List<ShuffleDeletionStep>();
        var state = 0;
        foreach (var ev in plantTrace)
        {
            if (ev == null) throw new ArgumentException("Trace cannot contain null events.", nameof(plantTrace));
            if (!_observableEvents.Contains(ev)) continue;
            if (!_policy.TryGetValue((state, ev), out var action))
                throw new InvalidOperationException($"Event '{ev}' is not defined at enforcer state {state}.");

            steps.Add(new ShuffleDeletionStep(
                ev,
                Array.AsReadOnly(action.Emitted),
                Array.AsReadOnly(action.BufferAfter),
                action.WasDeleted,
                action.WasBuffered));
            state = action.NextState;
        }
        return steps.AsReadOnly();
    }

    /// <summary>
    /// Verifies that applying this enforcer to <paramref name="plantTrace"/> produces an observable stream
    /// that stays valid in the intruder's observer, never enters a secret-only state estimate, and preserves
    /// any configured utility constraints at every step.
    /// </summary>
    /// <param name="plantTrace">A valid trace of the plant.</param>
    /// <returns><c>true</c> if every step satisfies public safety, current-state opacity, and utility; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    public bool VerifyOutputTraceOpacity(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var xObs = 0;
        var zObs = 0;
        if (_observer.IsSecret[zObs]) return false;

        foreach (var step in Simulate(plantTrace))
        {
            if (!_observer.TryStep(xObs, step.InputEvent, out xObs))
                return false;

            foreach (var emitted in step.EmittedEvents)
            {
                if (!_observer.TryStep(zObs, emitted, out zObs))
                    return false;
                if (_observer.IsSecret[zObs])
                    return false;
            }

            for (var u = 0; u < _utilityCount; u++)
            {
                if (_inUtility[xObs, u] && !_inUtility[zObs, u])
                    return false;
            }
        }

        return true;
    }
}

/// <summary>
/// A deterministic event-replacement transducer that enforces current-state opacity by replacing
/// observable events according to an allowed replacement relation.
/// </summary>
/// <remarks>
/// Implements the event-replacement opacity enforcement framework of L. N. R. Reis, L. K. Carvalho,
/// and M. V. Moreira, "Enforcing current-state opacity of Cyber-Physical Systems with multiple channels
/// using event replacements", <em>IFAC-PapersOnLine</em> 58(1), 7-12, 2024. doi:10.1016/j.ifacol.2024.07.002.
/// </remarks>
public sealed class EventReplacementOpacityEnforcer
{
    private readonly HashSet<AbstractEvent> _observableEvents;
    private readonly Dictionary<(int State, AbstractEvent Input), (int NextState, AbstractEvent Replacement)> _policy;
    private readonly Dictionary<AbstractState, int> _stateIndex;
    private readonly OpacityObfuscationAlgorithms.IndexedObserver _observer;

    internal EventReplacementOpacityEnforcer(
        DFA enforcerAutomaton,
        DFA allEnforcementAutomaton,
        IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>> allowedReplacements,
        HashSet<AbstractEvent> observableEvents,
        Dictionary<(int State, AbstractEvent Input), (int NextState, AbstractEvent Replacement)> policy,
        Dictionary<AbstractState, int> stateIndex,
        OpacityObfuscationAlgorithms.IndexedObserver observer)
    {
        EnforcerAutomaton = enforcerAutomaton;
        AllEnforcementAutomaton = allEnforcementAutomaton;
        AllowedReplacements = allowedReplacements;
        _observableEvents = observableEvents;
        _policy = policy;
        _stateIndex = stateIndex;
        _observer = observer;
    }

    /// <summary>Gets the deterministic automaton tracking the extracted replacement policy's states over observable inputs.</summary>
    public DFA EnforcerAutomaton { get; }

    /// <summary>
    /// Gets the all-enforcement policy-map automaton capturing all winning event-replacement policies.
    /// Transitions are labeled with <c>"input/replacement"</c> events.
    /// </summary>
    public DFA AllEnforcementAutomaton { get; }

    /// <summary>Gets the effective allowed replacement map used during synthesis.</summary>
    public IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>> AllowedReplacements { get; }

    /// <summary>
    /// Returns the replacement event selected by the deterministic policy for <paramref name="inputEvent"/>
    /// at <paramref name="enforcerState"/>.
    /// </summary>
    /// <param name="enforcerState">A state belonging to <see cref="EnforcerAutomaton"/>.</param>
    /// <param name="inputEvent">An observable event enabled at <paramref name="enforcerState"/>.</param>
    /// <returns>The replacement observable event emitted to the public channel.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <c>null</c>.</exception>
    /// <exception cref="KeyNotFoundException">Thrown when the state/event pair is not defined in the policy.</exception>
    public AbstractEvent GetReplacement(AbstractState enforcerState, AbstractEvent inputEvent)
    {
        if (enforcerState == null) throw new ArgumentNullException(nameof(enforcerState));
        if (inputEvent == null) throw new ArgumentNullException(nameof(inputEvent));
        if (!_stateIndex.TryGetValue(enforcerState, out var idx) || !_policy.TryGetValue((idx, inputEvent), out var entry))
            throw new KeyNotFoundException($"No replacement defined for state '{enforcerState}' and event '{inputEvent}'.");
        return entry.Replacement;
    }

    /// <summary>
    /// Applies the deterministic replacement policy to a plant event trace and returns the replaced observable stream.
    /// </summary>
    /// <param name="plantTrace">Sequence of plant events (unobservable events are skipped).</param>
    /// <returns>The sequence of replacement observable events emitted to the intruder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when an observable event in <paramref name="plantTrace"/> is not feasible at the current enforcer state.
    /// </exception>
    public IReadOnlyList<AbstractEvent> Apply(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var output = new List<AbstractEvent>();
        var state = 0;
        foreach (var ev in plantTrace)
        {
            if (ev == null) throw new ArgumentException("Trace cannot contain null events.", nameof(plantTrace));
            if (!_observableEvents.Contains(ev)) continue;
            if (!_policy.TryGetValue((state, ev), out var action))
                throw new InvalidOperationException($"Event '{ev}' is not defined at replacement enforcer state {state}.");
            output.Add(action.Replacement);
            state = action.NextState;
        }
        return output.AsReadOnly();
    }

    /// <summary>
    /// Verifies that applying this replacement policy to <paramref name="plantTrace"/> yields a valid
    /// intruder observation trace that never lands in a secret-only state estimate.
    /// </summary>
    /// <param name="plantTrace">A valid trace of the plant.</param>
    /// <returns><c>true</c> if every emitted replacement preserves public safety and current-state opacity; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    public bool VerifyOutputTraceOpacity(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var zObs = 0;
        if (_observer.IsSecret[zObs]) return false;
        foreach (var emitted in Apply(plantTrace))
        {
            if (!_observer.TryStep(zObs, emitted, out zObs))
                return false;
            if (_observer.IsSecret[zObs])
                return false;
        }
        return true;
    }
}

/// <summary>
/// Provides synthesis algorithms for enforcing current-state opacity via output obfuscation:
/// shuffle and deletions (with optional utility constraints) and event replacements.
/// </summary>
/// <remarks>
/// <para>
/// References:
/// </para>
/// <list type="bullet">
///   <item><description>R. J. Barcelos and J. C. Basilio, "Enforcing current-state opacity through shuffle and deletions", <em>Automatica</em> 133, 109836, 2021. doi:10.1016/j.automatica.2021.109836.</description></item>
///   <item><description>R. J. Barcelos and J. C. Basilio, "Ensuring utility while enforcing current-state opacity", <em>IFAC-PapersOnLine</em> 56(2), 4595-4600, 2023. doi:10.1016/j.ifacol.2023.10.962.</description></item>
///   <item><description>L. N. R. Reis, L. K. Carvalho, and M. V. Moreira, "Enforcing current-state opacity of Cyber-Physical Systems with multiple channels using event replacements", <em>IFAC-PapersOnLine</em> 58(1), 7-12, 2024. doi:10.1016/j.ifacol.2024.07.002.</description></item>
/// </list>
/// </remarks>
public static class OpacityObfuscationAlgorithms
{
    #region Internal Indexed Observer Helper

    internal sealed class IndexedObserver
    {
        public readonly AbstractEvent[] ObservableEvents;
        public readonly Dictionary<AbstractEvent, int> EventToIndex;
        public readonly int[][] Estimates;
        public readonly bool[] IsSecret;
        public readonly Dictionary<int, int>[] Next;
        public readonly Dictionary<AbstractState, int> PlantStateToIndex;

        private IndexedObserver(
            AbstractEvent[] observableEvents,
            Dictionary<AbstractEvent, int> eventToIndex,
            int[][] estimates,
            bool[] isSecret,
            Dictionary<int, int>[] next,
            Dictionary<AbstractState, int> plantStateToIndex)
        {
            ObservableEvents = observableEvents;
            EventToIndex = eventToIndex;
            Estimates = estimates;
            IsSecret = isSecret;
            Next = next;
            PlantStateToIndex = plantStateToIndex;
        }

        public bool TryStep(int obsState, AbstractEvent ev, out int nextState)
        {
            nextState = -1;
            return EventToIndex.TryGetValue(ev, out var evIdx) && Next[obsState].TryGetValue(evIdx, out nextState);
        }

        public static IndexedObserver Build(
            DFA plant,
            HashSet<AbstractState> secretStates,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var plantStates = plant.States.ToArray();
            var stateToIdx = new Dictionary<AbstractState, int>(plantStates.Length);
            for (var i = 0; i < plantStates.Length; i++)
                stateToIdx[plantStates[i]] = i;

            var isSecretPlant = new bool[plantStates.Length];
            for (var i = 0; i < plantStates.Length; i++)
                isSecretPlant[i] = secretStates.Contains(plantStates[i]);

            var obsEvents = plant.Events.Where(e => !unobservableEvents.Contains(e)).ToArray();
            var obsEventToIdx = new Dictionary<AbstractEvent, int>(obsEvents.Length);
            for (var i = 0; i < obsEvents.Length; i++)
                obsEventToIdx[obsEvents[i]] = i;

            var unobsAdj = new List<int>[plantStates.Length];
            var obsAdj = new List<(int EventIdx, int Dest)>[plantStates.Length];
            for (var i = 0; i < plantStates.Length; i++)
            {
                unobsAdj[i] = new List<int>();
                obsAdj[i] = new List<(int, int)>();
            }

            foreach (var t in plant.Transitions)
            {
                var src = stateToIdx[t.Origin];
                var dst = stateToIdx[t.Destination];
                if (unobservableEvents.Contains(t.Trigger))
                    unobsAdj[src].Add(dst);
                else if (obsEventToIdx.TryGetValue(t.Trigger, out var eIdx))
                    obsAdj[src].Add((eIdx, dst));
            }

            int[] UnobsReach(IEnumerable<int> seeds)
            {
                var visited = new HashSet<int>();
                var queue = new Queue<int>();
                foreach (var s in seeds)
                {
                    if (visited.Add(s)) queue.Enqueue(s);
                }
                while (queue.Count > 0)
                {
                    var u = queue.Dequeue();
                    foreach (var v in unobsAdj[u])
                    {
                        if (visited.Add(v)) queue.Enqueue(v);
                    }
                }
                var arr = visited.ToArray();
                Array.Sort(arr);
                return arr;
            }

            var comparer = new IntArrayComparer();
            var estimateToId = new Dictionary<int[], int>(comparer);
            var estimates = new List<int[]>();
            var isSecret = new List<bool>();
            var next = new List<Dictionary<int, int>>();
            var work = new Queue<int>();

            int Intern(int[] est)
            {
                if (estimateToId.TryGetValue(est, out var id)) return id;
                id = estimates.Count;
                estimateToId[est] = id;
                estimates.Add(est);
                var allSecret = est.Length > 0;
                for (var i = 0; i < est.Length; i++)
                {
                    if (!isSecretPlant[est[i]]) { allSecret = false; break; }
                }
                isSecret.Add(allSecret);
                next.Add(new Dictionary<int, int>());
                work.Enqueue(id);
                return id;
            }

            Intern(UnobsReach(new[] { stateToIdx[plant.InitialState] }));

            while (work.Count > 0)
            {
                var id = work.Dequeue();
                var est = estimates[id];
                var byEvent = new Dictionary<int, List<int>>();
                foreach (var q in est)
                {
                    foreach (var (eIdx, dst) in obsAdj[q])
                    {
                        if (!byEvent.TryGetValue(eIdx, out var list))
                        {
                            list = new List<int>();
                            byEvent[eIdx] = list;
                        }
                        list.Add(dst);
                    }
                }

                foreach (var kvp in byEvent)
                {
                    var targetEst = UnobsReach(kvp.Value);
                    var targetId = Intern(targetEst);
                    next[id][kvp.Key] = targetId;
                }
            }

            return new IndexedObserver(
                obsEvents,
                obsEventToIdx,
                estimates.ToArray(),
                isSecret.ToArray(),
                next.ToArray(),
                stateToIdx);
        }
    }

    internal sealed class IntArrayComparer : IEqualityComparer<int[]>
    {
        public bool Equals(int[] x, int[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
            {
                if (x[i] != y[i]) return false;
            }
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            if (obj == null) return 0;
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < obj.Length; i++)
                    hash = hash * 31 + obj[i];
                return hash;
            }
        }
    }

    private readonly struct BufferStateKey : IEquatable<BufferStateKey>
    {
        public readonly int XObs;
        public readonly int ZObs;
        public readonly int[] Buffer;
        private readonly int _hash;

        public BufferStateKey(int xObs, int zObs, int[] buffer)
        {
            XObs = xObs;
            ZObs = zObs;
            Buffer = buffer;
            unchecked
            {
                var h = 17;
                h = h * 31 + xObs;
                h = h * 31 + zObs;
                for (var i = 0; i < buffer.Length; i++)
                    h = h * 31 + buffer[i];
                _hash = h;
            }
        }

        public bool Equals(BufferStateKey other)
        {
            if (XObs != other.XObs || ZObs != other.ZObs || Buffer.Length != other.Buffer.Length)
                return false;
            for (var i = 0; i < Buffer.Length; i++)
            {
                if (Buffer[i] != other.Buffer[i]) return false;
            }
            return true;
        }

        public override bool Equals(object obj) => obj is BufferStateKey other && Equals(other);
        public override int GetHashCode() => _hash;
    }

    private sealed class ShuffleCandidateAction
    {
        public int TargetPlantStateId;
        public int[] EmittedIndices;
        public int[] BufferAfterIndices;
        public bool WasDeleted;
        public bool WasBuffered;
        public int Cost;
    }

    #endregion

    #region Shuffle & Deletion Opacity Enforcement (+ Utility)

    /// <summary>
    /// Synthesizes a shuffle-and-deletion current-state opacity enforcer (with optional utility constraints)
    /// for <paramref name="plant"/>.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="secretStates">States to conceal from the intruder at every observable instant.</param>
    /// <param name="unobservableEvents">Events unobservable to both the enforcer and the intruder.</param>
    /// <param name="enforcer">
    /// When this method returns <c>true</c>, receives the synthesized deterministic
    /// <see cref="ShuffleDeletionOpacityEnforcer"/>; otherwise <c>null</c>.
    /// </param>
    /// <param name="options">
    /// Optional configuration controlling buffer capacity, shuffle/deletion permissions, and utility constraints.
    /// When <c>null</c>, uses <see cref="ShuffleDeletionEnforcerOptions"/> defaults (<c>MaxBufferSize = 1</c>,
    /// both shuffle and deletion enabled, no utility constraints).
    /// </param>
    /// <returns>
    /// <c>true</c> if a valid shuffle-and-deletion opacity enforcer exists within the configured bounds;
    /// otherwise <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plant"/>, <paramref name="secretStates"/>, or
    /// <paramref name="unobservableEvents"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when a collection contains <c>null</c> or an option value is out of range.
    /// </exception>
    public static bool SynthesizeShuffleDeletionOpacityEnforcer(
        DFA plant,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        out ShuffleDeletionOpacityEnforcer enforcer,
        ShuffleDeletionEnforcerOptions options = null)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var secrets = ValidateSet(secretStates, nameof(secretStates));
        var unobs = ValidateSet(unobservableEvents, nameof(unobservableEvents));
        options ??= new ShuffleDeletionEnforcerOptions();
        if (options.MaxBufferSize < 0)
            throw new ArgumentException("MaxBufferSize cannot be negative.", nameof(options));
        if (options.MaxGameStates <= 0)
            throw new ArgumentException("MaxGameStates must be positive.", nameof(options));

        enforcer = null;
        if (plant.Size == 0) return false;

        var observer = IndexedObserver.Build(plant, secrets, unobs);
        if (observer.IsSecret[0]) return false;

        var maxBuffer = options.AllowShuffle ? options.MaxBufferSize : 0;
        var criticalSet = options.Utility != null
            ? new HashSet<AbstractEvent>(options.Utility.CriticalEvents)
            : new HashSet<AbstractEvent>();

        var deletableIdx = new bool[observer.ObservableEvents.Length];
        if (options.AllowDeletion)
        {
            HashSet<AbstractEvent> explicitDeletable = null;
            if (options.DeletableEvents != null)
                explicitDeletable = ValidateSet(options.DeletableEvents, nameof(options));

            for (var i = 0; i < observer.ObservableEvents.Length; i++)
            {
                var ev = observer.ObservableEvents[i];
                if (criticalSet.Contains(ev)) continue;
                if (explicitDeletable == null || explicitDeletable.Contains(ev))
                    deletableIdx[i] = true;
            }
        }

        // Precompute utility membership for each observer state
        var utilitySets = options.Utility?.UtilityStateSets ?? Array.Empty<IReadOnlyCollection<AbstractState>>();
        var utilityCount = utilitySets.Count;
        var inUtility = new bool[observer.Estimates.Length, utilityCount];
        for (var u = 0; u < utilityCount; u++)
        {
            var uPlantIdx = new HashSet<int>();
            foreach (var s in utilitySets[u])
            {
                if (observer.PlantStateToIndex.TryGetValue(s, out var idx))
                    uPlantIdx.Add(idx);
            }

            for (var obsId = 0; obsId < observer.Estimates.Length; obsId++)
            {
                var est = observer.Estimates[obsId];
                var allIn = est.Length > 0;
                for (var k = 0; k < est.Length; k++)
                {
                    if (!uPlantIdx.Contains(est[k])) { allIn = false; break; }
                }
                inUtility[obsId, u] = allIn;
            }
        }

        bool UtilitySatisfied(int xObs, int zObs)
        {
            for (var u = 0; u < utilityCount; u++)
            {
                if (inUtility[xObs, u] && !inUtility[zObs, u]) return false;
            }
            return true;
        }

        // Build two-player safety arena:
        // Plant states: BufferStateKey(xObs, zObs, Buffer)
        // Decision states: (plantStateId, inputEventIdx) -> list of ShuffleCandidateAction
        var keyToId = new Dictionary<BufferStateKey, int>();
        var keys = new List<BufferStateKey>();
        var plantTransitions = new List<Dictionary<int, List<ShuffleCandidateAction>>>();
        var work = new Queue<int>();

        int InternPlant(BufferStateKey key)
        {
            if (keyToId.TryGetValue(key, out var id)) return id;
            if (keys.Count >= options.MaxGameStates) return -1;
            id = keys.Count;
            keyToId[key] = id;
            keys.Add(key);
            plantTransitions.Add(new Dictionary<int, List<ShuffleCandidateAction>>());
            work.Enqueue(id);
            return id;
        }

        InternPlant(new BufferStateKey(0, 0, Array.Empty<int>()));

        while (work.Count > 0)
        {
            var stateId = work.Dequeue();
            var key = keys[stateId];
            var xObs = key.XObs;
            var zObs = key.ZObs;
            var buf = key.Buffer;

            foreach (var kvp in observer.Next[xObs])
            {
                var evIdx = kvp.Key;
                var xNext = kvp.Value;
                var actions = new List<ShuffleCandidateAction>();
                plantTransitions[stateId][evIdx] = actions;

                // Mode 1: Keep event evIdx (pool = buf U {evIdx})
                var keepPool = InsertSorted(buf, evIdx);
                ExplorePoolEmissions(
                    observer, keepPool, maxBuffer, zObs, xNext, evIdx, wasDeleted: false,
                    buf, UtilitySatisfied, InternPlant, actions);

                // Mode 2: Delete event evIdx (if allowed, pool = buf)
                if (deletableIdx[evIdx])
                {
                    ExplorePoolEmissions(
                        observer, buf, maxBuffer, zObs, xNext, evIdx, wasDeleted: true,
                        buf, UtilitySatisfied, InternPlant, actions);
                }
            }
        }

        // Co-inductive backward safety pruning (greatest fixed point)
        var stateCount = keys.Count;
        var losing = new bool[stateCount];
        var revDeps = new List<int>[stateCount];
        for (var i = 0; i < stateCount; i++)
            revDeps[i] = new List<int>();

        for (var s = 0; s < stateCount; s++)
        {
            foreach (var kvp in plantTransitions[s])
            {
                foreach (var act in kvp.Value)
                    revDeps[act.TargetPlantStateId].Add(s);
            }
        }

        bool IsCurrentlyLosing(int s)
        {
            foreach (var kvp in plantTransitions[s])
            {
                var hasWinning = false;
                foreach (var act in kvp.Value)
                {
                    if (!losing[act.TargetPlantStateId])
                    {
                        hasWinning = true;
                        break;
                    }
                }
                if (!hasWinning) return true;
            }
            return false;
        }

        var pruneQueue = new Queue<int>();
        for (var s = 0; s < stateCount; s++)
        {
            if (IsCurrentlyLosing(s))
            {
                losing[s] = true;
                pruneQueue.Enqueue(s);
            }
        }

        while (pruneQueue.Count > 0)
        {
            var bad = pruneQueue.Dequeue();
            foreach (var pred in revDeps[bad])
            {
                if (!losing[pred] && IsCurrentlyLosing(pred))
                {
                    losing[pred] = true;
                    pruneQueue.Enqueue(pred);
                }
            }
        }

        if (losing[0]) return false;

        var winningCount = 0;
        for (var i = 0; i < stateCount; i++)
            if (!losing[i]) winningCount++;

        // Extract deterministic policy via BFS from state 0, choosing minimum-distortion winning actions
        var policy = new Dictionary<(int State, AbstractEvent Input), ShuffleDeletionOpacityEnforcer.ActionRecord>();
        var reachableMap = new Dictionary<int, int> { [0] = 0 };
        var bfs = new Queue<int>();
        bfs.Enqueue(0);

        var dfaStates = new List<AbstractState> { new State("e0", Marking.Marked) };
        var dfaTransitions = new List<Transition>();
        var maxBufferUsed = 0;
        var usesDeletions = false;
        var usesShuffles = false;

        while (bfs.Count > 0)
        {
            var gameState = bfs.Dequeue();
            var compactState = reachableMap[gameState];

            foreach (var kvp in plantTransitions[gameState])
            {
                var evIdx = kvp.Key;
                var ev = observer.ObservableEvents[evIdx];

                ShuffleCandidateAction best = null;
                foreach (var act in kvp.Value)
                {
                    if (losing[act.TargetPlantStateId]) continue;
                    if (best == null || act.Cost < best.Cost)
                        best = act;
                }

                if (best == null) return false;

                if (!reachableMap.TryGetValue(best.TargetPlantStateId, out var targetCompact))
                {
                    targetCompact = dfaStates.Count;
                    reachableMap[best.TargetPlantStateId] = targetCompact;
                    dfaStates.Add(new State($"e{targetCompact}", Marking.Marked));
                    bfs.Enqueue(best.TargetPlantStateId);
                }

                var emittedEvents = new AbstractEvent[best.EmittedIndices.Length];
                for (var i = 0; i < best.EmittedIndices.Length; i++)
                    emittedEvents[i] = observer.ObservableEvents[best.EmittedIndices[i]];

                var bufAfterEvents = new AbstractEvent[best.BufferAfterIndices.Length];
                for (var i = 0; i < best.BufferAfterIndices.Length; i++)
                    bufAfterEvents[i] = observer.ObservableEvents[best.BufferAfterIndices[i]];

                if (bufAfterEvents.Length > maxBufferUsed) maxBufferUsed = bufAfterEvents.Length;
                if (best.WasDeleted) usesDeletions = true;
                if (best.WasBuffered) usesShuffles = true;

                policy[(compactState, ev)] = new ShuffleDeletionOpacityEnforcer.ActionRecord(
                    targetCompact, emittedEvents, bufAfterEvents, best.WasDeleted, best.WasBuffered);
                dfaTransitions.Add(new Transition(dfaStates[compactState], ev, dfaStates[targetCompact]));
            }
        }

        var enforcerDfa = new DFA(dfaTransitions, dfaStates[0], $"ShuffleDeletionEnforcer({plant.Name})");
        var obsSet = new HashSet<AbstractEvent>(observer.ObservableEvents);

        enforcer = new ShuffleDeletionOpacityEnforcer(
            enforcerDfa,
            winningCount,
            maxBufferUsed,
            usesDeletions,
            usesShuffles,
            obsSet,
            policy,
            observer,
            inUtility,
            utilityCount);
        return true;
    }

    private static void ExplorePoolEmissions(
        IndexedObserver observer,
        int[] pool,
        int maxBuffer,
        int zStart,
        int xNext,
        int inputEvIdx,
        bool wasDeleted,
        int[] prevBuffer,
        Func<int, int, bool> utilitySatisfied,
        Func<BufferStateKey, int> internPlant,
        List<ShuffleCandidateAction> actions)
    {
        var used = new bool[pool.Length];
        var emitted = new List<int>(pool.Length);
        var seenTargets = new HashSet<(int TargetId, int Cost)>();

        void Dfs(int zCur, int remaining)
        {
            if (remaining <= maxBuffer && utilitySatisfied(xNext, zCur))
            {
                var remBuf = new int[remaining];
                var pos = 0;
                for (var i = 0; i < pool.Length; i++)
                {
                    if (!used[i]) remBuf[pos++] = pool[i];
                }

                var targetId = internPlant(new BufferStateKey(xNext, zCur, remBuf));
                if (targetId >= 0)
                {
                    var isExactPassThrough = !wasDeleted && emitted.Count == 1 && emitted[0] == inputEvIdx &&
                                             prevBuffer.Length == 0 && remBuf.Length == 0;
                    var wasBuffered = !wasDeleted && !isExactPassThrough &&
                                      (remBuf.Length > 0 || emitted.Count != 1 || emitted[0] != inputEvIdx);

                    var cost = isExactPassThrough
                        ? 0
                        : (wasDeleted ? 1000 : 10) + remBuf.Length * 5 + emitted.Count;

                    if (seenTargets.Add((targetId, cost)))
                    {
                        actions.Add(new ShuffleCandidateAction
                        {
                            TargetPlantStateId = targetId,
                            EmittedIndices = emitted.ToArray(),
                            BufferAfterIndices = remBuf,
                            WasDeleted = wasDeleted,
                            WasBuffered = wasBuffered,
                            Cost = cost
                        });
                    }
                }
            }

            if (remaining == 0) return;

            var lastTried = -1;
            for (var i = 0; i < pool.Length; i++)
            {
                if (used[i]) continue;
                var ev = pool[i];
                if (ev == lastTried) continue; // avoid duplicate permutations of identical buffered events
                lastTried = ev;

                if (!observer.Next[zCur].TryGetValue(ev, out var zNext)) continue;
                if (observer.IsSecret[zNext]) continue;

                used[i] = true;
                emitted.Add(ev);
                Dfs(zNext, remaining - 1);
                emitted.RemoveAt(emitted.Count - 1);
                used[i] = false;
            }
        }

        Dfs(zStart, pool.Length);
    }

    private static int[] InsertSorted(int[] sorted, int value)
    {
        var result = new int[sorted.Length + 1];
        var i = 0;
        while (i < sorted.Length && sorted[i] < value)
        {
            result[i] = sorted[i];
            i++;
        }
        result[i] = value;
        for (var j = i; j < sorted.Length; j++)
            result[j + 1] = sorted[j];
        return result;
    }

    private static bool ArraysEqual(int[] a, int[] b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    #endregion

    #region Event Replacement Opacity Enforcement

    /// <summary>
    /// Synthesizes an event-replacement current-state opacity enforcer using an explicit allowed-replacement map.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="unobservableEvents">Events unobservable to both the enforcer and the intruder.</param>
    /// <param name="allowedReplacements">
    /// Maps each observable event to the collection of observable events that may replace it.
    /// Any observable event omitted from this map defaults to identity replacement <c>{ e }</c>.
    /// </param>
    /// <param name="enforcer">
    /// When this method returns <c>true</c>, receives the synthesized <see cref="EventReplacementOpacityEnforcer"/>;
    /// otherwise <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if a valid event-replacement opacity policy exists; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a collection contains <c>null</c> or an unobservable replacement event.</exception>
    public static bool SynthesizeEventReplacementOpacityEnforcer(
        DFA plant,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        IDictionary<AbstractEvent, IEnumerable<AbstractEvent>> allowedReplacements,
        out EventReplacementOpacityEnforcer enforcer)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (allowedReplacements == null) throw new ArgumentNullException(nameof(allowedReplacements));
        var secrets = ValidateSet(secretStates, nameof(secretStates));
        var unobs = ValidateSet(unobservableEvents, nameof(unobservableEvents));

        enforcer = null;
        if (plant.Size == 0) return false;

        var observer = IndexedObserver.Build(plant, secrets, unobs);
        if (observer.IsSecret[0]) return false;

        var obsCount = observer.ObservableEvents.Length;
        var repIndices = new int[obsCount][];
        var effectiveMap = new Dictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>>(obsCount);

        for (var i = 0; i < obsCount; i++)
        {
            var ev = observer.ObservableEvents[i];
            if (allowedReplacements.TryGetValue(ev, out var targets))
            {
                if (targets == null)
                    throw new ArgumentException($"Allowed replacements for event '{ev}' cannot be null.", nameof(allowedReplacements));
                var idxSet = new HashSet<int>();
                var evList = new List<AbstractEvent>();
                foreach (var rep in targets)
                {
                    if (rep == null)
                        throw new ArgumentException("Replacement collection cannot contain null.", nameof(allowedReplacements));
                    if (unobs.Contains(rep))
                        throw new ArgumentException($"Replacement event '{rep}' cannot be unobservable.", nameof(allowedReplacements));
                    if (observer.EventToIndex.TryGetValue(rep, out var repIdx) && idxSet.Add(repIdx))
                        evList.Add(rep);
                }
                repIndices[i] = idxSet.ToArray();
                effectiveMap[ev] = Array.AsReadOnly(evList.ToArray());
            }
            else
            {
                repIndices[i] = new[] { i };
                effectiveMap[ev] = Array.AsReadOnly(new[] { ev });
            }
        }

        // Build game over (xObs, zObs)
        var pairToId = new Dictionary<(int X, int Z), int>();
        var pairs = new List<(int X, int Z)>();
        var transitions = new List<Dictionary<int, List<(int RepIdx, int TargetId)>>>();
        var queue = new Queue<int>();

        int InternPair(int x, int z)
        {
            if (pairToId.TryGetValue((x, z), out var id)) return id;
            id = pairs.Count;
            pairToId[(x, z)] = id;
            pairs.Add((x, z));
            transitions.Add(new Dictionary<int, List<(int, int)>>());
            queue.Enqueue(id);
            return id;
        }

        InternPair(0, 0);

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            var (x, z) = pairs[id];
            foreach (var kvp in observer.Next[x])
            {
                var evIdx = kvp.Key;
                var xNext = kvp.Value;
                var choices = new List<(int, int)>();
                transitions[id][evIdx] = choices;

                foreach (var repIdx in repIndices[evIdx])
                {
                    if (!observer.Next[z].TryGetValue(repIdx, out var zNext)) continue;
                    if (observer.IsSecret[zNext]) continue;
                    var targetId = InternPair(xNext, zNext);
                    choices.Add((repIdx, targetId));
                }
            }
        }

        // Backward safety pruning (All-Enforcement Structure)
        var stateCount = pairs.Count;
        var losing = new bool[stateCount];
        var revDeps = new List<int>[stateCount];
        for (var i = 0; i < stateCount; i++)
            revDeps[i] = new List<int>();

        for (var s = 0; s < stateCount; s++)
        {
            foreach (var kvp in transitions[s])
            {
                foreach (var (_, target) in kvp.Value)
                    revDeps[target].Add(s);
            }
        }

        bool IsLosing(int s)
        {
            foreach (var kvp in transitions[s])
            {
                var hasWin = false;
                foreach (var (_, target) in kvp.Value)
                {
                    if (!losing[target]) { hasWin = true; break; }
                }
                if (!hasWin) return true;
            }
            return false;
        }

        var pruneQueue = new Queue<int>();
        for (var s = 0; s < stateCount; s++)
        {
            if (IsLosing(s))
            {
                losing[s] = true;
                pruneQueue.Enqueue(s);
            }
        }

        while (pruneQueue.Count > 0)
        {
            var bad = pruneQueue.Dequeue();
            foreach (var pred in revDeps[bad])
            {
                if (!losing[pred] && IsLosing(pred))
                {
                    losing[pred] = true;
                    pruneQueue.Enqueue(pred);
                }
            }
        }

        if (losing[0]) return false;

        // Build All-Enforcement Automaton (states reachable from 0 via winning choices)
        var allStateMap = new Dictionary<int, AbstractState>();
        var allTransitions = new List<Transition>();
        var pairEvents = new Dictionary<(int InIdx, int RepIdx), AbstractEvent>();
        var allQueue = new Queue<int>();
        allStateMap[0] = new State("a0", Marking.Marked);
        allQueue.Enqueue(0);

        while (allQueue.Count > 0)
        {
            var s = allQueue.Dequeue();
            var srcState = allStateMap[s];
            foreach (var kvp in transitions[s])
            {
                var evIdx = kvp.Key;
                foreach (var (repIdx, target) in kvp.Value)
                {
                    if (losing[target]) continue;
                    if (!allStateMap.TryGetValue(target, out var dstState))
                    {
                        dstState = new State($"a{allStateMap.Count}", Marking.Marked);
                        allStateMap[target] = dstState;
                        allQueue.Enqueue(target);
                    }
                    if (!pairEvents.TryGetValue((evIdx, repIdx), out var pairEv))
                    {
                        pairEv = new Event($"{observer.ObservableEvents[evIdx]}/{observer.ObservableEvents[repIdx]}",
                            Controllability.Controllable);
                        pairEvents[(evIdx, repIdx)] = pairEv;
                    }
                    allTransitions.Add(new Transition(srcState, pairEv, dstState));
                }
            }
        }

        var allEnforcementDfa = new DFA(allTransitions, allStateMap[0], $"AllEventReplacements({plant.Name})");

        // Extract deterministic policy (prefer identity replacement when winning)
        var policy = new Dictionary<(int State, AbstractEvent Input), (int NextState, AbstractEvent Replacement)>();
        var detMap = new Dictionary<int, int> { [0] = 0 };
        var detStates = new List<AbstractState> { new State("r0", Marking.Marked) };
        var detStateIndex = new Dictionary<AbstractState, int> { [detStates[0]] = 0 };
        var detTransitions = new List<Transition>();
        var detQueue = new Queue<int>();
        detQueue.Enqueue(0);

        while (detQueue.Count > 0)
        {
            var s = detQueue.Dequeue();
            var compact = detMap[s];
            foreach (var kvp in transitions[s])
            {
                var evIdx = kvp.Key;
                var ev = observer.ObservableEvents[evIdx];

                var chosenRep = -1;
                var chosenTarget = -1;
                foreach (var (repIdx, target) in kvp.Value)
                {
                    if (losing[target]) continue;
                    if (repIdx == evIdx)
                    {
                        chosenRep = repIdx;
                        chosenTarget = target;
                        break;
                    }
                    if (chosenRep < 0)
                    {
                        chosenRep = repIdx;
                        chosenTarget = target;
                    }
                }

                if (chosenRep < 0) return false;

                if (!detMap.TryGetValue(chosenTarget, out var dstCompact))
                {
                    dstCompact = detStates.Count;
                    detMap[chosenTarget] = dstCompact;
                    var st = new State($"r{dstCompact}", Marking.Marked);
                    detStates.Add(st);
                    detStateIndex[st] = dstCompact;
                    detQueue.Enqueue(chosenTarget);
                }

                policy[(compact, ev)] = (dstCompact, observer.ObservableEvents[chosenRep]);
                detTransitions.Add(new Transition(detStates[compact], ev, detStates[dstCompact]));
            }
        }

        var enforcerDfa = new DFA(detTransitions, detStates[0], $"EventReplacementEnforcer({plant.Name})");
        enforcer = new EventReplacementOpacityEnforcer(
            enforcerDfa,
            allEnforcementDfa,
            new ReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>>(effectiveMap),
            new HashSet<AbstractEvent>(observer.ObservableEvents),
            policy,
            detStateIndex,
            observer);
        return true;
    }

    /// <summary>
    /// Synthesizes an event-replacement current-state opacity enforcer for a multi-channel system
    /// where events assigned to the same channel may replace one another.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="unobservableEvents">Events unobservable to both the enforcer and the intruder.</param>
    /// <param name="channels">
    /// Collection of communication channels, each represented as a set of mutually replaceable observable events.
    /// Every observable event can always be passed through unchanged.
    /// </param>
    /// <param name="enforcer">
    /// When this method returns <c>true</c>, receives the synthesized <see cref="EventReplacementOpacityEnforcer"/>;
    /// otherwise <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if a valid channel-based event-replacement policy exists; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a channel is <c>null</c> or contains <c>null</c> or an unobservable event.</exception>
    public static bool SynthesizeEventReplacementOpacityEnforcer(
        DFA plant,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<IEnumerable<AbstractEvent>> channels,
        out EventReplacementOpacityEnforcer enforcer)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (channels == null) throw new ArgumentNullException(nameof(channels));
        var unobs = ValidateSet(unobservableEvents, nameof(unobservableEvents));

        var map = new Dictionary<AbstractEvent, HashSet<AbstractEvent>>();
        foreach (var ev in plant.Events)
        {
            if (!unobs.Contains(ev))
                map[ev] = new HashSet<AbstractEvent> { ev };
        }

        foreach (var ch in channels)
        {
            if (ch == null) throw new ArgumentException("Channels cannot contain null.", nameof(channels));
            var members = new List<AbstractEvent>();
            foreach (var ev in ch)
            {
                if (ev == null) throw new ArgumentException("Channel cannot contain null event.", nameof(channels));
                if (unobs.Contains(ev))
                    throw new ArgumentException($"Channel event '{ev}' cannot be unobservable.", nameof(channels));
                members.Add(ev);
            }

            foreach (var a in members)
            {
                if (!map.TryGetValue(a, out var set))
                {
                    set = new HashSet<AbstractEvent> { a };
                    map[a] = set;
                }
                foreach (var b in members)
                    set.Add(b);
            }
        }

        var dict = new Dictionary<AbstractEvent, IEnumerable<AbstractEvent>>(map.Count);
        foreach (var kvp in map)
            dict[kvp.Key] = kvp.Value;

        return SynthesizeEventReplacementOpacityEnforcer(plant, secretStates, unobs, dict, out enforcer);
    }

    internal static HashSet<T> ValidateSet<T>(IEnumerable<T> items, string paramName) where T : class
    {
        if (items == null) throw new ArgumentNullException(paramName);
        var set = new HashSet<T>();
        foreach (var item in items)
        {
            if (item == null) throw new ArgumentException("Collection cannot contain null.", paramName);
            set.Add(item);
        }
        return set;
    }

    #endregion
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Synthesizes a shuffle-and-deletion current-state opacity enforcer (with optional utility constraints)
    /// for this automaton.
    /// </summary>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="unobservableEvents">Events unobservable to both the enforcer and the intruder.</param>
    /// <param name="enforcer">Receives the synthesized enforcer when feasible; otherwise <c>null</c>.</param>
    /// <param name="options">Optional buffer, shuffle/deletion, and utility configuration.</param>
    /// <returns><c>true</c> if a valid shuffle-and-deletion opacity enforcer exists; otherwise <c>false</c>.</returns>
    public bool SynthesizeShuffleDeletionOpacityEnforcer(
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        out ShuffleDeletionOpacityEnforcer enforcer,
        ShuffleDeletionEnforcerOptions options = null) =>
        OpacityObfuscationAlgorithms.SynthesizeShuffleDeletionOpacityEnforcer(
            this, secretStates, unobservableEvents, out enforcer, options);

    /// <summary>
    /// Synthesizes an event-replacement current-state opacity enforcer for this automaton using an explicit replacement map.
    /// </summary>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="unobservableEvents">Events unobservable to both the enforcer and the intruder.</param>
    /// <param name="allowedReplacements">Allowed replacement events for each observable event.</param>
    /// <param name="enforcer">Receives the synthesized enforcer when feasible; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> if a valid event-replacement policy exists; otherwise <c>false</c>.</returns>
    public bool SynthesizeEventReplacementOpacityEnforcer(
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        IDictionary<AbstractEvent, IEnumerable<AbstractEvent>> allowedReplacements,
        out EventReplacementOpacityEnforcer enforcer) =>
        OpacityObfuscationAlgorithms.SynthesizeEventReplacementOpacityEnforcer(
            this, secretStates, unobservableEvents, allowedReplacements, out enforcer);

    /// <summary>
    /// Synthesizes an event-replacement current-state opacity enforcer for this automaton using multi-channel replacement groups.
    /// </summary>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="unobservableEvents">Events unobservable to both the enforcer and the intruder.</param>
    /// <param name="channels">Sets of mutually replaceable observable events.</param>
    /// <param name="enforcer">Receives the synthesized enforcer when feasible; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> if a valid channel-based replacement policy exists; otherwise <c>false</c>.</returns>
    public bool SynthesizeEventReplacementOpacityEnforcer(
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<IEnumerable<AbstractEvent>> channels,
        out EventReplacementOpacityEnforcer enforcer) =>
        OpacityObfuscationAlgorithms.SynthesizeEventReplacementOpacityEnforcer(
            this, secretStates, unobservableEvents, channels, out enforcer);
}
