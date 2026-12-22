using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Configuration options for synthesizing an opacity-enforcing edit function under incomparable observations.
/// </summary>
public sealed class EditFunctionOptions
{
    /// <summary>Gets or sets whether event insertions are permitted. Defaults to <c>true</c>.</summary>
    public bool AllowInsertion { get; set; } = true;

    /// <summary>Gets or sets whether event deletions are permitted for shared events. Defaults to <c>true</c>.</summary>
    public bool AllowDeletion { get; set; } = true;

    /// <summary>Gets or sets whether event substitutions are permitted for shared events. Defaults to <c>true</c>.</summary>
    public bool AllowSubstitution { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum number of intruder-observable events that may be inserted at a single
    /// defender-observable step. Defaults to <c>1</c>.
    /// </summary>
    public int MaxInsertionLength { get; set; } = 1;

    /// <summary>
    /// Gets or sets the subset of intruder-observable events allowed for insertions and substitutions,
    /// or <c>null</c> to allow all intruder-observable plant events.
    /// </summary>
    public IEnumerable<AbstractEvent> InsertableEvents { get; set; }

    /// <summary>
    /// Gets or sets the subset of shared events eligible for deletion, or <c>null</c> to allow deleting
    /// any event in <c>Sigma_d cap Sigma_i</c>.
    /// </summary>
    public IEnumerable<AbstractEvent> DeletableEvents { get; set; }

    /// <summary>
    /// Gets or sets the subset of shared events eligible for substitution, or <c>null</c> to allow substituting
    /// any event in <c>Sigma_d cap Sigma_i</c>.
    /// </summary>
    public IEnumerable<AbstractEvent> SubstitutableEvents { get; set; }

    /// <summary>
    /// Gets or sets an upper bound on the number of explored defender information states before aborting synthesis.
    /// Defaults to <c>50000</c>.
    /// </summary>
    public int MaxGameStates { get; set; } = 50000;
}

/// <summary>
/// Describes a single plant event step processed by an <see cref="OpacityEditFunction"/>.
/// </summary>
public sealed class EditFunctionStep
{
    internal EditFunctionStep(
        AbstractEvent plantEvent,
        bool observedByDefender,
        IReadOnlyList<AbstractEvent> emittedToIntruder)
    {
        PlantEvent = plantEvent;
        ObservedByDefender = observedByDefender;
        EmittedToIntruder = emittedToIntruder;
    }

    /// <summary>Gets the event executed by the plant.</summary>
    public AbstractEvent PlantEvent { get; }

    /// <summary>Gets whether the defender observed and processed <see cref="PlantEvent"/>.</summary>
    public bool ObservedByDefender { get; }

    /// <summary>
    /// Gets the sequence of intruder-observable events seen by the intruder at this step
    /// (edited by the defender if in <c>Sigma_d</c>, passed through directly if in <c>Sigma_i  Sigma_d</c>,
    /// or empty if unobservable to both).
    /// </summary>
    public IReadOnlyList<AbstractEvent> EmittedToIntruder { get; }
}

/// <summary>
/// A deterministic edit function that enforces current-state opacity via insertions, deletions, and substitutions
/// when the defender's observable alphabet <c>Sigma_d</c> and the intruder's observable alphabet <c>Sigma_i</c>
/// may be incomparable.
/// </summary>
/// <remarks>
/// Based on W. Duan, C. Liu, M. P. Fanti, C. N. Hadjicostis, and Z. Li,
/// "Opacity Enforcement in Discrete Event Systems via Edit Functions with Incomparable Observations",
/// arXiv:2410.08471, 2024/2025.
/// </remarks>
public sealed class OpacityEditFunction
{
    private readonly HashSet<AbstractEvent> _defenderObs;
    private readonly HashSet<AbstractEvent> _intruderObs;
    private readonly Dictionary<(int State, AbstractEvent Input), (int NextState, AbstractEvent[] Emitted)> _policy;
    private readonly OpacityObfuscationAlgorithms.IndexedObserver _intruderObserver;

    internal OpacityEditFunction(
        DFA enforcerAutomaton,
        int allEditStateCount,
        HashSet<AbstractEvent> defenderObs,
        HashSet<AbstractEvent> intruderObs,
        Dictionary<(int State, AbstractEvent Input), (int NextState, AbstractEvent[] Emitted)> policy,
        OpacityObfuscationAlgorithms.IndexedObserver intruderObserver)
    {
        EnforcerAutomaton = enforcerAutomaton;
        AllEditStateCount = allEditStateCount;
        _defenderObs = defenderObs;
        _intruderObs = intruderObs;
        _policy = policy;
        _intruderObserver = intruderObserver;

        DefenderObservableEvents = Array.AsReadOnly(defenderObs.ToArray());
        IntruderObservableEvents = Array.AsReadOnly(intruderObs.ToArray());
        AreObservationsIncomparable =
            defenderObs.Any(e => !intruderObs.Contains(e)) &&
            intruderObs.Any(e => !defenderObs.Contains(e));
    }

    /// <summary>Gets the deterministic automaton encoding the edit function's state transitions over <c>Sigma_d</c>.</summary>
    public DFA EnforcerAutomaton { get; }

    /// <summary>Gets the number of winning defender information states in the all-edit game structure.</summary>
    public int AllEditStateCount { get; }

    /// <summary>Gets the defender's observable alphabet <c>Sigma_d</c>.</summary>
    public IReadOnlyCollection<AbstractEvent> DefenderObservableEvents { get; }

    /// <summary>Gets the intruder's observable alphabet <c>Sigma_i</c>.</summary>
    public IReadOnlyCollection<AbstractEvent> IntruderObservableEvents { get; }

    /// <summary>
    /// Gets whether <see cref="DefenderObservableEvents"/> and <see cref="IntruderObservableEvents"/> are strictly
    /// incomparable (neither is a subset of the other).
    /// </summary>
    public bool AreObservationsIncomparable { get; }

    /// <summary>
    /// Applies the edit function to a full plant trace and returns the resulting event sequence observed by the intruder.
    /// </summary>
    /// <param name="plantTrace">Sequence of events generated by the plant over its full alphabet <c>Sigma</c>.</param>
    /// <returns>The sequence of events in <c>Sigma_i*</c> observed by the intruder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a defender-observable event is not defined at the current edit-function state.
    /// </exception>
    public IReadOnlyList<AbstractEvent> Apply(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var output = new List<AbstractEvent>();
        foreach (var step in Simulate(plantTrace))
            output.AddRange(step.EmittedToIntruder);
        return output.AsReadOnly();
    }

    /// <summary>
    /// Simulates the edit function step-by-step on a full plant trace, detailing what the defender observes
    /// and what the intruder receives at each plant event.
    /// </summary>
    /// <param name="plantTrace">Sequence of events generated by the plant.</param>
    /// <returns>One <see cref="EditFunctionStep"/> per event in <paramref name="plantTrace"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a defender-observable event is not defined at the current edit-function state.
    /// </exception>
    public IReadOnlyList<EditFunctionStep> Simulate(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var steps = new List<EditFunctionStep>();
        var state = 0;

        foreach (var ev in plantTrace)
        {
            if (ev == null) throw new ArgumentException("Trace cannot contain null events.", nameof(plantTrace));
            if (_defenderObs.Contains(ev))
            {
                if (!_policy.TryGetValue((state, ev), out var action))
                    throw new InvalidOperationException($"Defender event '{ev}' is not defined at edit state {state}.");
                steps.Add(new EditFunctionStep(ev, observedByDefender: true, Array.AsReadOnly(action.Emitted)));
                state = action.NextState;
            }
            else if (_intruderObs.Contains(ev))
            {
                // Intruder-only event: bypasses the defender untouched
                steps.Add(new EditFunctionStep(ev, observedByDefender: false, Array.AsReadOnly(new[] { ev })));
            }
            else
            {
                // Unobservable to both defender and intruder
                steps.Add(new EditFunctionStep(ev, observedByDefender: false, Array.Empty<AbstractEvent>()));
            }
        }

        return steps.AsReadOnly();
    }

    /// <summary>
    /// Verifies that applying this edit function to <paramref name="plantTrace"/> produces an intruder observation
    /// stream that is valid in the intruder's observer and never reaches a secret-only state estimate.
    /// </summary>
    /// <param name="plantTrace">A valid trace of the plant.</param>
    /// <returns><c>true</c> if every intruder observation preserves public safety and current-state opacity; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plantTrace"/> is <c>null</c>.</exception>
    public bool VerifyOutputTraceOpacity(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var qIntruder = 0;
        if (_intruderObserver.IsSecret[qIntruder]) return false;

        foreach (var emitted in Apply(plantTrace))
        {
            if (!_intruderObserver.TryStep(qIntruder, emitted, out qIntruder))
                return false;
            if (_intruderObserver.IsSecret[qIntruder])
                return false;
        }
        return true;
    }
}

/// <summary>
/// Provides synthesis algorithms for enforcing current-state opacity via general edit functions
/// (insertions, deletions, and substitutions) under incomparable defender and intruder observations.
/// </summary>
/// <remarks>
/// Reference: W. Duan, C. Liu, M. P. Fanti, C. N. Hadjicostis, and Z. Li,
/// "Opacity Enforcement in Discrete Event Systems via Edit Functions with Incomparable Observations",
/// arXiv:2410.08471, 2024/2025.
/// </remarks>
public static class OpacityEditFunctionAlgorithms
{
    private sealed class LongArrayComparer : IEqualityComparer<long[]>
    {
        public bool Equals(long[] x, long[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(long[] obj)
        {
            if (obj == null) return 0;
            unchecked
            {
                var h = 17;
                for (var i = 0; i < obj.Length; i++)
                    h = h * 31 + obj[i].GetHashCode();
                return h;
            }
        }
    }

    private sealed class EditCandidate
    {
        public int TargetInfoStateId;
        public int[] EmittedIntruderIndices;
        public int Cost;
    }

    private static long PackPair(int plantIdx, int intruderObsIdx) =>
        ((long)plantIdx << 32) | (uint)intruderObsIdx;

    private static int UnpackPlant(long packed) => (int)(packed >> 32);
    private static int UnpackIntruder(long packed) => (int)(uint)packed;

    /// <summary>
    /// Synthesizes a deterministic opacity-enforcing edit function for <paramref name="plant"/> where the defender
    /// observes <paramref name="defenderObservableEvents"/> (<c>Sigma_d</c>) and the intruder observes
    /// <paramref name="intruderObservableEvents"/> (<c>Sigma_i</c>), which may be incomparable.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="defenderObservableEvents">Events observable to the defender (<c>Sigma_d</c>).</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_i</c>).</param>
    /// <param name="editFunction">
    /// When this method returns <c>true</c>, receives the synthesized <see cref="OpacityEditFunction"/>;
    /// otherwise <c>null</c>.
    /// </param>
    /// <param name="options">
    /// Optional edit permissions and bounds. When <c>null</c>, defaults to insertion, deletion, and substitution
    /// all enabled with <see cref="EditFunctionOptions.MaxInsertionLength"/> equal to <c>1</c>.
    /// </param>
    /// <returns>
    /// <c>true</c> if an enforceable publicly and privately safe edit function exists within the configured bounds;
    /// otherwise <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a collection contains <c>null</c> or an option is out of range.</exception>
    public static bool SynthesizeEditFunctionOpacityEnforcer(
        DFA plant,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> defenderObservableEvents,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        out OpacityEditFunction editFunction,
        EditFunctionOptions options = null)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var secrets = OpacityObfuscationAlgorithms.ValidateSet(secretStates, nameof(secretStates));
        var defObs = OpacityObfuscationAlgorithms.ValidateSet(defenderObservableEvents, nameof(defenderObservableEvents));
        var intObs = OpacityObfuscationAlgorithms.ValidateSet(intruderObservableEvents, nameof(intruderObservableEvents));
        options ??= new EditFunctionOptions();
        if (options.MaxInsertionLength < 0)
            throw new ArgumentException("MaxInsertionLength cannot be negative.", nameof(options));
        if (options.MaxGameStates <= 0)
            throw new ArgumentException("MaxGameStates must be positive.", nameof(options));

        editFunction = null;
        if (plant.Size == 0) return false;

        // Build intruder's observer over Sigma_i
        var unobsForIntruder = new HashSet<AbstractEvent>(plant.Events.Where(e => !intObs.Contains(e)));
        var intruderObserver = OpacityObfuscationAlgorithms.IndexedObserver.Build(plant, secrets, unobsForIntruder);
        if (intruderObserver.IsSecret[0]) return false;

        // Index plant states and transitions partitioned into:
        //  - defender-observable events Sigma_d
        //  - non-defender events (Sigma  Sigma_d), tagged with intruder event index (-1 if not in Sigma_i)
        var plantStateToIdx = intruderObserver.PlantStateToIndex;
        var plantStateCount = plantStateToIdx.Count;
        var defEvents = plant.Events.Where(e => defObs.Contains(e)).ToArray();
        var defEventToIdx = new Dictionary<AbstractEvent, int>(defEvents.Length);
        for (var i = 0; i < defEvents.Length; i++)
            defEventToIdx[defEvents[i]] = i;

        var defAdj = new List<(int DefEvIdx, int Dest)>[plantStateCount];
        var nonDefAdj = new List<(int IntruderEvIdx, int Dest)>[plantStateCount];
        for (var i = 0; i < plantStateCount; i++)
        {
            defAdj[i] = new List<(int, int)>();
            nonDefAdj[i] = new List<(int, int)>();
        }

        foreach (var t in plant.Transitions)
        {
            var src = plantStateToIdx[t.Origin];
            var dst = plantStateToIdx[t.Destination];
            if (defEventToIdx.TryGetValue(t.Trigger, out var dIdx))
            {
                defAdj[src].Add((dIdx, dst));
            }
            else
            {
                var iIdx = intruderObserver.EventToIndex.TryGetValue(t.Trigger, out var idx) ? idx : -1;
                nonDefAdj[src].Add((iIdx, dst));
            }
        }

        // Precompute edit permissions per defender event and insertable intruder events
        var insertableIndices = new List<int>();
        if (options.InsertableEvents != null)
        {
            var allowedIns = OpacityObfuscationAlgorithms.ValidateSet(options.InsertableEvents, nameof(options));
            for (var i = 0; i < intruderObserver.ObservableEvents.Length; i++)
                if (allowedIns.Contains(intruderObserver.ObservableEvents[i])) insertableIndices.Add(i);
        }
        else
        {
            for (var i = 0; i < intruderObserver.ObservableEvents.Length; i++)
                insertableIndices.Add(i);
        }

        var deletableDef = new bool[defEvents.Length];
        var substitutableDef = new bool[defEvents.Length];
        var sharedIntruderIdx = new int[defEvents.Length];

        HashSet<AbstractEvent> explicitDel = options.DeletableEvents != null
            ? OpacityObfuscationAlgorithms.ValidateSet(options.DeletableEvents, nameof(options))
            : null;
        HashSet<AbstractEvent> explicitSub = options.SubstitutableEvents != null
            ? OpacityObfuscationAlgorithms.ValidateSet(options.SubstitutableEvents, nameof(options))
            : null;

        for (var i = 0; i < defEvents.Length; i++)
        {
            var ev = defEvents[i];
            if (intruderObserver.EventToIndex.TryGetValue(ev, out var iIdx))
            {
                sharedIntruderIdx[i] = iIdx;
                deletableDef[i] = options.AllowDeletion && (explicitDel == null || explicitDel.Contains(ev));
                substitutableDef[i] = options.AllowSubstitution && (explicitSub == null || explicitSub.Contains(ev));
            }
            else
            {
                sharedIntruderIdx[i] = -1;
            }
        }

        // Closure UR_d(seed) under Sigma  Sigma_d; returns null if any reachable pair violates public or opacity safety
        long[] CloseUnderNonDefender(IEnumerable<long> seeds)
        {
            var visited = new HashSet<long>();
            var q = new Queue<long>();
            foreach (var p in seeds)
            {
                var qInt = UnpackIntruder(p);
                if (qInt < 0 || intruderObserver.IsSecret[qInt]) return null;
                if (visited.Add(p)) q.Enqueue(p);
            }

            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                var x = UnpackPlant(cur);
                var qInt = UnpackIntruder(cur);

                foreach (var (iEvIdx, xNext) in nonDefAdj[x])
                {
                    var qNext = qInt;
                    if (iEvIdx >= 0)
                    {
                        if (!intruderObserver.Next[qInt].TryGetValue(iEvIdx, out qNext))
                            return null; // Public safety violation on intruder-only event
                        if (intruderObserver.IsSecret[qNext])
                            return null; // Opacity violation on intruder-only event
                    }
                    var nextPair = PackPair(xNext, qNext);
                    if (visited.Add(nextPair)) q.Enqueue(nextPair);
                }
            }

            var arr = visited.ToArray();
            Array.Sort(arr);
            return arr;
        }

        var initialInfo = CloseUnderNonDefender(new[] { PackPair(plantStateToIdx[plant.InitialState], 0) });
        if (initialInfo == null) return false;

        // Build two-player safety arena over safe closed defender information states
        var infoToId = new Dictionary<long[], int>(new LongArrayComparer());
        var infoStates = new List<long[]>();
        var gameTransitions = new List<Dictionary<int, List<EditCandidate>>>();
        var work = new Queue<int>();

        int InternInfo(long[] info)
        {
            if (infoToId.TryGetValue(info, out var id)) return id;
            if (infoStates.Count >= options.MaxGameStates) return -1;
            id = infoStates.Count;
            infoToId[info] = id;
            infoStates.Add(info);
            gameTransitions.Add(new Dictionary<int, List<EditCandidate>>());
            work.Enqueue(id);
            return id;
        }

        InternInfo(initialInfo);

        var maxInsLen = options.AllowInsertion ? options.MaxInsertionLength : 0;

        while (work.Count > 0)
        {
            var id = work.Dequeue();
            var info = infoStates[id];

            // Group post-event raw pairs I_e by defender event e
            var byDefEvent = new Dictionary<int, List<long>>();
            foreach (var pair in info)
            {
                var x = UnpackPlant(pair);
                var qInt = UnpackIntruder(pair);
                foreach (var (dIdx, xNext) in defAdj[x])
                {
                    if (!byDefEvent.TryGetValue(dIdx, out var list))
                    {
                        list = new List<long>();
                        byDefEvent[dIdx] = list;
                    }
                    list.Add(PackPair(xNext, qInt));
                }
            }

            foreach (var kvp in byDefEvent)
            {
                var dIdx = kvp.Key;
                var rawPairs = kvp.Value;
                var candidates = new List<EditCandidate>();
                gameTransitions[id][dIdx] = candidates;

                var sharedIdx = sharedIntruderIdx[dIdx];
                var seenTargets = new HashSet<(int TargetId, int Cost)>();

                void TryCommitWord(long[] currentPairs, List<int> word, int cost)
                {
                    var closed = CloseUnderNonDefender(currentPairs);
                    if (closed == null) return;
                    var targetId = InternInfo(closed);
                    if (targetId < 0) return;
                    if (seenTargets.Add((targetId, cost)))
                    {
                        candidates.Add(new EditCandidate
                        {
                            TargetInfoStateId = targetId,
                            EmittedIntruderIndices = word.ToArray(),
                            Cost = cost
                        });
                    }
                }

                bool TryAdvanceAll(long[] currentPairs, int intruderEvIdx, out long[] nextPairs)
                {
                    nextPairs = new long[currentPairs.Length];
                    for (var i = 0; i < currentPairs.Length; i++)
                    {
                        var x = UnpackPlant(currentPairs[i]);
                        var q = UnpackIntruder(currentPairs[i]);
                        if (!intruderObserver.Next[q].TryGetValue(intruderEvIdx, out var qNext) ||
                            intruderObserver.IsSecret[qNext])
                        {
                            nextPairs = null;
                            return false;
                        }
                        nextPairs[i] = PackPair(x, qNext);
                    }
                    return true;
                }

                var rawArray = rawPairs.ToArray();
                var wordBuf = new List<int>(maxInsLen + 1);

                // Helper to explore inserting 0..remainingIns events from insertableIndices
                void ExploreSuffixInsertions(long[] curPairs, int remainingIns, int baseCost)
                {
                    TryCommitWord(curPairs, wordBuf, baseCost);
                    if (remainingIns <= 0) return;

                    for (var k = 0; k < insertableIndices.Count; k++)
                    {
                        var insEv = insertableIndices[k];
                        if (!TryAdvanceAll(curPairs, insEv, out var nextPairs)) continue;
                        wordBuf.Add(insEv);
                        ExploreSuffixInsertions(nextPairs, remainingIns - 1, baseCost + 20);
                        wordBuf.RemoveAt(wordBuf.Count - 1);
                    }
                }

                if (sharedIdx >= 0)
                {
                    // Case A: e in Sigma_d cap Sigma_i
                    // 1. Keep e (with 0..maxInsLen insertions before/after)
                    void ExploreKeepWithInsertions(long[] curPairs, int remainingIns, bool emittedBase, int cost)
                    {
                        if (emittedBase)
                        {
                            ExploreSuffixInsertions(curPairs, remainingIns, cost);
                            return;
                        }

                        // Emit base event e now
                        if (TryAdvanceAll(curPairs, sharedIdx, out var afterBase))
                        {
                            wordBuf.Add(sharedIdx);
                            ExploreKeepWithInsertions(afterBase, remainingIns, emittedBase: true, cost);
                            wordBuf.RemoveAt(wordBuf.Count - 1);
                        }

                        // Or insert an event before e
                        if (remainingIns > 0)
                        {
                            for (var k = 0; k < insertableIndices.Count; k++)
                            {
                                var insEv = insertableIndices[k];
                                if (!TryAdvanceAll(curPairs, insEv, out var nextPairs)) continue;
                                wordBuf.Add(insEv);
                                ExploreKeepWithInsertions(nextPairs, remainingIns - 1, emittedBase: false, cost + 20);
                                wordBuf.RemoveAt(wordBuf.Count - 1);
                            }
                        }
                    }

                    ExploreKeepWithInsertions(rawArray, maxInsLen, emittedBase: false, cost: 0);

                    // 2. Delete e (and optionally insert up to maxInsLen events)
                    if (deletableDef[dIdx])
                    {
                        ExploreSuffixInsertions(rawArray, maxInsLen, baseCost: 5);
                    }

                    // 3. Substitute e with another intruder-observable event (and optionally insert)
                    if (substitutableDef[dIdx])
                    {
                        for (var k = 0; k < insertableIndices.Count; k++)
                        {
                            var subEv = insertableIndices[k];
                            if (subEv == sharedIdx) continue;
                            if (!TryAdvanceAll(rawArray, subEv, out var afterSub)) continue;
                            wordBuf.Add(subEv);
                            ExploreSuffixInsertions(afterSub, maxInsLen, baseCost: 10);
                            wordBuf.RemoveAt(wordBuf.Count - 1);
                        }
                    }
                }
                else
                {
                    // Case B: e in Sigma_d  Sigma_i (defender-only event: default emits nothing, or inserts up to maxInsLen events)
                    ExploreSuffixInsertions(rawArray, maxInsLen, baseCost: 0);
                }
            }
        }

        // Co-inductive backward safety pruning
        var stateCount = infoStates.Count;
        var losing = new bool[stateCount];
        var revDeps = new List<int>[stateCount];
        for (var i = 0; i < stateCount; i++)
            revDeps[i] = new List<int>();

        for (var s = 0; s < stateCount; s++)
        {
            foreach (var kvp in gameTransitions[s])
            {
                foreach (var act in kvp.Value)
                    revDeps[act.TargetInfoStateId].Add(s);
            }
        }

        bool IsLosing(int s)
        {
            foreach (var kvp in gameTransitions[s])
            {
                var hasWin = false;
                foreach (var act in kvp.Value)
                {
                    if (!losing[act.TargetInfoStateId]) { hasWin = true; break; }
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

        var winningCount = 0;
        for (var i = 0; i < stateCount; i++)
            if (!losing[i]) winningCount++;

        // Extract deterministic edit function via BFS from state 0
        var policy = new Dictionary<(int State, AbstractEvent Input), (int NextState, AbstractEvent[] Emitted)>();
        var compactMap = new Dictionary<int, int> { [0] = 0 };
        var dfaStates = new List<AbstractState> { new State("f0", Marking.Marked) };
        var dfaTransitions = new List<Transition>();
        var bfs = new Queue<int>();
        bfs.Enqueue(0);

        while (bfs.Count > 0)
        {
            var s = bfs.Dequeue();
            var compact = compactMap[s];
            foreach (var kvp in gameTransitions[s])
            {
                var dIdx = kvp.Key;
                var ev = defEvents[dIdx];

                EditCandidate best = null;
                foreach (var cand in kvp.Value)
                {
                    if (losing[cand.TargetInfoStateId]) continue;
                    if (best == null || cand.Cost < best.Cost)
                        best = cand;
                }

                if (best == null) return false;

                if (!compactMap.TryGetValue(best.TargetInfoStateId, out var dstCompact))
                {
                    dstCompact = dfaStates.Count;
                    compactMap[best.TargetInfoStateId] = dstCompact;
                    dfaStates.Add(new State($"f{dstCompact}", Marking.Marked));
                    bfs.Enqueue(best.TargetInfoStateId);
                }

                var emitted = new AbstractEvent[best.EmittedIntruderIndices.Length];
                for (var i = 0; i < best.EmittedIntruderIndices.Length; i++)
                    emitted[i] = intruderObserver.ObservableEvents[best.EmittedIntruderIndices[i]];

                policy[(compact, ev)] = (dstCompact, emitted);
                dfaTransitions.Add(new Transition(dfaStates[compact], ev, dfaStates[dstCompact]));
            }
        }

        var enforcerDfa = new DFA(dfaTransitions, dfaStates[0], $"EditFunctionEnforcer({plant.Name})");
        editFunction = new OpacityEditFunction(
            enforcerDfa,
            winningCount,
            defObs,
            intObs,
            policy,
            intruderObserver);
        return true;
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Synthesizes a deterministic opacity-enforcing edit function for this automaton when defender and intruder
    /// observable alphabets may be incomparable.
    /// </summary>
    /// <param name="secretStates">States to conceal from the intruder.</param>
    /// <param name="defenderObservableEvents">Events observable to the defender (<c>Sigma_d</c>).</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_i</c>).</param>
    /// <param name="editFunction">Receives the synthesized edit function when feasible; otherwise <c>null</c>.</param>
    /// <param name="options">Optional edit permissions and bounds.</param>
    /// <returns><c>true</c> if an enforceable edit function exists; otherwise <c>false</c>.</returns>
    public bool SynthesizeEditFunctionOpacityEnforcer(
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> defenderObservableEvents,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        out OpacityEditFunction editFunction,
        EditFunctionOptions options = null) =>
        OpacityEditFunctionAlgorithms.SynthesizeEditFunctionOpacityEnforcer(
            this, secretStates, defenderObservableEvents, intruderObservableEvents, out editFunction, options);
}
