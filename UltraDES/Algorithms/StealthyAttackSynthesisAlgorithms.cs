using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Selects the winning criterion for stealthy cyber-attack synthesis.
/// </summary>
public enum StealthyAttackMode
{
    /// <summary>
    /// Existential (possibilistic) stealthy attack: synthesizes a stealthy attack policy and witness trace
    /// under which the plant can reach an unsafe state without alerting the supervisor.
    /// </summary>
    Possibilistic,

    /// <summary>
    /// Game-based (guaranteed) stealthy attack: synthesizes a stealthy winning strategy in the attacker-plant
    /// bipartite game that forces the plant into an unsafe state regardless of plant nondeterminism.
    /// </summary>
    Guaranteed
}

/// <summary>
/// Specifies attacker sensor and actuator compromise capabilities for stealthy attack synthesis and
/// attack-resilient supervisor synthesis.
/// </summary>
/// <remarks>
/// Per-event capability sets for a single supervisor. For the distinction from the ALTER and
/// coordination-control models in the literature, see <see cref="StealthyAttackSynthesisAlgorithms"/>.
/// </remarks>
public sealed class StealthyAttackCapabilities
{
    /// <summary>
    /// Initializes a new <see cref="StealthyAttackCapabilities"/> instance.
    /// </summary>
    /// <param name="unobservableEvents">Events unobservable to the supervisor, or <c>null</c> if all events are observable.</param>
    /// <param name="compromisedSensorInsertions">Observable events the attacker can inject into the sensor channel, or <c>null</c> for none.</param>
    /// <param name="compromisedSensorDeletions">Observable events the attacker can erase from the sensor channel, or <c>null</c> for none.</param>
    /// <param name="compromisedSensorReplacements">Mapping from real observable events to replacement observations, or <c>null</c> for none.</param>
    /// <param name="compromisedActuators">Controllable events the attacker can forcibly enable (and optionally disable), or <c>null</c> for none.</param>
    /// <param name="canDisableCompromisedActuators">If <c>true</c>, the attacker can also forcibly disable events in <paramref name="compromisedActuators"/>.</param>
    /// <exception cref="ArgumentException">Thrown when any collection contains <c>null</c> or <see cref="Epsilon"/>.</exception>
    public StealthyAttackCapabilities(
        IEnumerable<AbstractEvent> unobservableEvents = null,
        IEnumerable<AbstractEvent> compromisedSensorInsertions = null,
        IEnumerable<AbstractEvent> compromisedSensorDeletions = null,
        IDictionary<AbstractEvent, IEnumerable<AbstractEvent>> compromisedSensorReplacements = null,
        IEnumerable<AbstractEvent> compromisedActuators = null,
        bool canDisableCompromisedActuators = false)
    {
        UnobservableEvents = CyberAttackInternalHelpers.ToReadOnlyEventSet(unobservableEvents, nameof(unobservableEvents));
        CompromisedSensorInsertions = CyberAttackInternalHelpers.ToReadOnlyEventSet(compromisedSensorInsertions, nameof(compromisedSensorInsertions));
        CompromisedSensorDeletions = CyberAttackInternalHelpers.ToReadOnlyEventSet(compromisedSensorDeletions, nameof(compromisedSensorDeletions));
        CompromisedSensorReplacements = CyberAttackInternalHelpers.ToReadOnlyReplacementMap(compromisedSensorReplacements, nameof(compromisedSensorReplacements));
        CompromisedActuators = CyberAttackInternalHelpers.ToReadOnlyEventSet(compromisedActuators, nameof(compromisedActuators));
        CanDisableCompromisedActuators = canDisableCompromisedActuators;
        DisableableActuators = canDisableCompromisedActuators ? CompromisedActuators : Array.Empty<AbstractEvent>();
    }

    // MITM capabilities already contain immutable, independently validated event sets.
    internal StealthyAttackCapabilities(MitmAttackCapabilities capabilities)
    {
        UnobservableEvents = capabilities.UnobservableEvents;
        CompromisedSensorInsertions = capabilities.VulnerableSensorInsertion;
        CompromisedSensorDeletions = capabilities.VulnerableSensorErasure;
        CompromisedSensorReplacements = capabilities.VulnerableSensorReplacements;
        CompromisedActuators = capabilities.VulnerableActuatorEnablement;
        DisableableActuators = capabilities.VulnerableActuatorDisablement;
        CanDisableCompromisedActuators = DisableableActuators.Count != 0;
    }

    /// <summary>Gets the events unobservable to the supervisor.</summary>
    public IReadOnlyCollection<AbstractEvent> UnobservableEvents { get; }

    /// <summary>Gets the observable events the attacker can insert into the sensor channel.</summary>
    public IReadOnlyCollection<AbstractEvent> CompromisedSensorInsertions { get; }

    /// <summary>Gets the observable events the attacker can delete from the sensor channel.</summary>
    public IReadOnlyCollection<AbstractEvent> CompromisedSensorDeletions { get; }

    /// <summary>Gets the mapping from observable events to fabricated replacement observations.</summary>
    public IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>> CompromisedSensorReplacements { get; }

    /// <summary>Gets the controllable events whose actuators are compromised by the attacker.</summary>
    public IReadOnlyCollection<AbstractEvent> CompromisedActuators { get; }

    /// <summary>Gets a value indicating whether the attacker can also forcibly disable compromised actuators.</summary>
    public bool CanDisableCompromisedActuators { get; }

    internal IReadOnlyCollection<AbstractEvent> DisableableActuators { get; }
}

/// <summary>
/// Reports the outcome of stealthy attack synthesis against a supervised discrete-event system.
/// </summary>
public sealed class StealthyAttackSynthesisResult
{
    internal StealthyAttackSynthesisResult(
        bool attackExists,
        StealthyAttackMode mode,
        IReadOnlyList<CyberAttackStep> witnessTrace,
        DFA attackerAutomaton,
        AbstractState reachedUnsafeState,
        int arenaStates)
    {
        AttackExists = attackExists;
        Mode = mode;
        WitnessTrace = witnessTrace;
        AttackerAutomaton = attackerAutomaton;
        ReachedUnsafeState = reachedUnsafeState;
        ArenaStates = arenaStates;
    }

    /// <summary>Gets a value indicating whether a stealthy damaging attack exists.</summary>
    public bool AttackExists { get; }

    /// <summary>Gets the attack synthesis mode that produced this result.</summary>
    public StealthyAttackMode Mode { get; }

    /// <summary>Gets a concrete stealthy attack witness trace reaching an unsafe state, or an empty list if none exists.</summary>
    public IReadOnlyList<CyberAttackStep> WitnessTrace { get; }

    /// <summary>Gets the synthesized stealthy attacker automaton, or <c>null</c> if no stealthy damaging attack exists.</summary>
    public DFA AttackerAutomaton { get; }

    /// <summary>Gets the unsafe plant state reached by <see cref="WitnessTrace"/>, or <c>null</c> if none exists.</summary>
    public AbstractState ReachedUnsafeState { get; }

    /// <summary>Gets the number of attacker-supervisor arena states explored.</summary>
    public int ArenaStates { get; }
}

/// <summary>
/// Reports the outcome of attack-resilient supervisor synthesis.
/// </summary>
public sealed class ResilientSupervisorSynthesisResult
{
    internal ResilientSupervisorSynthesisResult(
        bool success,
        DFA resilientSupervisor,
        int exploredBeliefStates,
        int winningBeliefStates,
        string message)
    {
        Success = success;
        ResilientSupervisor = resilientSupervisor;
        ExploredBeliefStates = exploredBeliefStates;
        WinningBeliefStates = winningBeliefStates;
        Message = message;
    }

    /// <summary>Gets a value indicating whether the search found an attack-resilient supervisor.</summary>
    public bool Success { get; }

    /// <summary>Gets the synthesized resilient supervisor automaton, or <c>null</c> if synthesis failed.</summary>
    public DFA ResilientSupervisor { get; }

    /// <summary>Gets the total number of belief states explored in the safety game.</summary>
    public int ExploredBeliefStates { get; }

    /// <summary>Gets the number of winning belief states after fixed-point pruning.</summary>
    public int WinningBeliefStates { get; }

    /// <summary>Gets a human-readable summary of the synthesis outcome.</summary>
    public string Message { get; }
}

/// <summary>
/// Implements stealthy sensor/actuator attack synthesis and game-based attack-resilient supervisor synthesis.
/// </summary>
/// <remarks>
/// The single-supervisor searches here use event capabilities and an arena or belief states.
/// Related work: F. Lin, R. Tai and R. Su, "Attack Synthesis in Supervisory Control of Discrete Event
/// Systems", WODES 2026, pp. 319–324, doi:10.1109/WODES69290.2026.11598314, describes ALTER attack
/// languages; F. Wang, J. Komenda and F. Lin, "Coordination Control of Discrete Event Systems under Cyber
/// Attacks", arXiv:2309.11965 (2023, revised 2026), studies local supervisors in coordination control.
/// Neither is cited as the source of this implementation.
/// </remarks>
public static class StealthyAttackSynthesisAlgorithms
{
    private readonly struct ArenaState : IEquatable<ArenaState>
    {
        public readonly int P;
        public readonly int S;
        public readonly int O;

        public ArenaState(int p, int s, int o)
        {
            P = p;
            S = s;
            O = o;
        }

        public bool Equals(ArenaState other) => P == other.P && S == other.S && O == other.O;
        public override bool Equals(object obj) => obj is ArenaState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(P, S, O);
    }

    /// <summary>
    /// Synthesizes a stealthy damaging sensor/actuator attacker against <c>(plant, supervisor)</c>,
    /// or proves that no stealthy damaging attack exists within <paramref name="capabilities"/>.
    /// </summary>
    /// <param name="plant">The plant automaton <c>G</c>.</param>
    /// <param name="supervisor">The supervisor automaton <c>S</c>.</param>
    /// <param name="unsafeStates">The set of unsafe plant states <c>Q_unsafe</c>.</param>
    /// <param name="capabilities">The attacker's sensor and actuator compromise capabilities.</param>
    /// <param name="mode">Whether to synthesize a possibilistic or guaranteed winning stealthy attack.</param>
    /// <returns>
    /// A <see cref="StealthyAttackSynthesisResult"/> containing the witness trace and attacker automaton if an attack exists.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when any required argument is <c>null</c>.</exception>
    public static StealthyAttackSynthesisResult SynthesizeStealthyAttack(
        this DFA plant,
        DFA supervisor,
        IEnumerable<AbstractState> unsafeStates,
        StealthyAttackCapabilities capabilities,
        StealthyAttackMode mode = StealthyAttackMode.Possibilistic)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        if (unsafeStates == null) throw new ArgumentNullException(nameof(unsafeStates));
        if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));

        var extraEvents = capabilities.CompromisedSensorInsertions
            .Concat(capabilities.CompromisedSensorDeletions)
            .Concat(capabilities.CompromisedActuators)
            .Concat(capabilities.CompromisedSensorReplacements.Keys)
            .Concat(capabilities.CompromisedSensorReplacements.Values.SelectMany(v => v));

        var sys = CyberAttackInternalHelpers.IndexSystem(
            plant,
            supervisor,
            unsafeStates,
            capabilities.UnobservableEvents,
            extraEvents);

        var obs = CyberAttackInternalHelpers.BuildNominalObserver(sys);
        var insMask = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.CompromisedSensorInsertions);
        var delMask = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.CompromisedSensorDeletions);
        var actMask = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.CompromisedActuators);
        var replMap = BuildReplacementIndexMap(sys, capabilities.CompromisedSensorReplacements);

        return mode == StealthyAttackMode.Guaranteed
            ? SynthesizeGuaranteedAttack(sys, obs, insMask, delMask, actMask, replMap,
                CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.DisableableActuators))
            : SynthesizePossibilisticAttack(sys, obs, insMask, delMask, actMask, replMap);
    }

    /// <summary>
    /// Synthesizes an attack-resilient supervisor that guarantees <paramref name="unsafeStates"/> is unreachable
    /// under all stealthy attacks within <paramref name="capabilities"/>.
    /// </summary>
    /// <param name="plant">The uncontrolled plant automaton <c>G</c>.</param>
    /// <param name="unsafeStates">The set of unsafe plant states <c>Q_unsafe</c>.</param>
    /// <param name="capabilities">The attacker's sensor and actuator compromise capabilities.</param>
    /// <param name="specification">
    /// Optional nominal supervisor or safety specification automaton whose restrictions are also respected,
    /// or <c>null</c> to synthesize directly over <paramref name="plant"/>.
    /// </param>
    /// <param name="maxBeliefStates">Maximum number of belief states to explore before aborting (default 50,000).</param>
    /// <returns>
    /// A <see cref="ResilientSupervisorSynthesisResult"/> containing the synthesized supervisor on success.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plant"/>, <paramref name="unsafeStates"/>, or <paramref name="capabilities"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxBeliefStates"/> is not positive.</exception>
    /// <remarks>
    /// At a belief state with at most six active optional controllable events, the search considers all
    /// subsets. Above six, it tests only a heuristic subset of control decisions; synthesis is not
    /// complete in that case. Failure does not establish that no resilient supervisor exists.
    /// Randomized safety checks found no unsafe successful result; this is not a proof of soundness.
    /// </remarks>
    public static ResilientSupervisorSynthesisResult SynthesizeAttackResilientSupervisor(
        this DFA plant,
        IEnumerable<AbstractState> unsafeStates,
        StealthyAttackCapabilities capabilities,
        DFA specification = null,
        int maxBeliefStates = 50000)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (unsafeStates == null) throw new ArgumentNullException(nameof(unsafeStates));
        if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));
        if (maxBeliefStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxBeliefStates), "Must be positive.");

        return SynthesizeAttackResilientSupervisorCore(
            plant,
            unsafeStates,
            capabilities,
            specification,
            maxBeliefStates,
            $"ResilientSupervisor({plant.Name})");
    }

    private static List<int>[] BuildReplacementIndexMap(
        CyberAttackInternalHelpers.IndexedSystem sys,
        IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>> map)
    {
        var arr = new List<int>[sys.EventCount];
        for (int i = 0; i < arr.Length; i++) arr[i] = new List<int>();
        foreach (var kv in map)
        {
            if (!sys.EventIndex.TryGetValue(kv.Key, out int src)) continue;
            foreach (var dstEv in kv.Value)
            {
                if (sys.EventIndex.TryGetValue(dstEv, out int dst) && !sys.Unobservable[dst])
                    arr[src].Add(dst);
            }
        }
        return arr;
    }

    private static List<(ArenaState next, CyberAttackStep step)> GetStealthySuccessors(
        CyberAttackInternalHelpers.IndexedSystem sys,
        CyberAttackInternalHelpers.NominalObserverData obs,
        bool[] insMask,
        bool[] delMask,
        bool[] actMask,
        List<int>[] replMap,
        ArenaState cur)
    {
        var result = new List<(ArenaState next, CyberAttackStep step)>();

        bool IsStealthyObs(int oIdx, int sIdx, int obsEvIdx, out int nextO, out int nextS)
        {
            nextO = -1;
            nextS = sIdx;
            if (!obs.Transitions[oIdx].TryGetValue(obsEvIdx, out nextO)) return false;
            if (sys.SupervisorAlphabet[obsEvIdx])
            {
                if (!sys.SupTransitions[sIdx].TryGetValue(obsEvIdx, out nextS)) return false;
            }
            return true;
        }

        // 1. Real plant events (normal, actuator enablement, sensor deletion, sensor replacement)
        foreach (var kv in sys.PlantTransitions[cur.P])
        {
            int eIdx = kv.Key;
            int nextP = kv.Value;
            var ev = sys.Events[eIdx];
            bool enabledBySup = sys.IsEnabledBySupervisor(cur.S, eIdx);
            bool forcedEnable = !enabledBySup && ev.IsControllable && actMask[eIdx];

            if (!enabledBySup && !forcedEnable) continue;

            if (sys.Unobservable[eIdx])
            {
                int nextS = enabledBySup ? sys.StepSupervisor(cur.S, eIdx) : cur.S;
                var kind = forcedEnable ? CyberAttackKind.ActuatorEnablement : CyberAttackKind.Normal;
                result.Add((
                    new ArenaState(nextP, nextS, cur.O),
                    new CyberAttackStep(ev, null, kind, sys.PlantStates[nextP], false)));
            }
            else
            {
                // Normal observation (only stealthy if enabled by S and accepted by Obs)
                if (enabledBySup && IsStealthyObs(cur.O, cur.S, eIdx, out int nextO, out int nextS))
                {
                    result.Add((
                        new ArenaState(nextP, nextS, nextO),
                        new CyberAttackStep(ev, ev, CyberAttackKind.Normal, sys.PlantStates[nextP], false)));
                }

                // Sensor deletion (stealthy for both enabled events and forced-enabled actuators)
                if (delMask[eIdx])
                {
                    var kind = forcedEnable ? CyberAttackKind.ActuatorEnablement : CyberAttackKind.SensorErasure;
                    result.Add((
                        new ArenaState(nextP, cur.S, cur.O),
                        new CyberAttackStep(ev, null, kind, sys.PlantStates[nextP], false)));
                }

                // Sensor replacement e -> e'
                foreach (int replIdx in replMap[eIdx])
                {
                    if (IsStealthyObs(cur.O, cur.S, replIdx, out int replNextO, out int replNextS))
                    {
                        result.Add((
                            new ArenaState(nextP, replNextS, replNextO),
                            new CyberAttackStep(ev, sys.Events[replIdx], CyberAttackKind.SensorReplacement, sys.PlantStates[nextP], false)));
                    }
                }
            }
        }

        // 2. Sensor insertions
        for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
        {
            if (!insMask[eIdx] || sys.Unobservable[eIdx]) continue;
            if (IsStealthyObs(cur.O, cur.S, eIdx, out int nextO, out int nextS))
            {
                result.Add((
                    new ArenaState(cur.P, nextS, nextO),
                    new CyberAttackStep(null, sys.Events[eIdx], CyberAttackKind.SensorInsertion, sys.PlantStates[cur.P], false)));
            }
        }

        return result;
    }

    private static StealthyAttackSynthesisResult SynthesizePossibilisticAttack(
        CyberAttackInternalHelpers.IndexedSystem sys,
        CyberAttackInternalHelpers.NominalObserverData obs,
        bool[] insMask,
        bool[] delMask,
        bool[] actMask,
        List<int>[] replMap)
    {
        var init = new ArenaState(0, 0, 0);
        var parents = new Dictionary<ArenaState, (ArenaState prev, CyberAttackStep step)?> { [init] = null };
        var queue = new Queue<ArenaState>();
        queue.Enqueue(init);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (sys.UnsafePlantStates[cur.P])
            {
                var stack = new Stack<CyberAttackStep>();
                var walk = cur;
                while (parents.TryGetValue(walk, out var info) && info.HasValue)
                {
                    stack.Push(info.Value.step);
                    walk = info.Value.prev;
                }
                var trace = new List<CyberAttackStep>(stack);
                var attackerDfa = BuildWitnessAttackerAutomaton(trace);
                return new StealthyAttackSynthesisResult(
                    attackExists: true,
                    mode: StealthyAttackMode.Possibilistic,
                    witnessTrace: trace,
                    attackerAutomaton: attackerDfa,
                    reachedUnsafeState: sys.PlantStates[cur.P],
                    arenaStates: parents.Count);
            }

            foreach (var (next, step) in GetStealthySuccessors(sys, obs, insMask, delMask, actMask, replMap, cur))
            {
                if (!parents.ContainsKey(next))
                {
                    parents[next] = (cur, step);
                    queue.Enqueue(next);
                }
            }
        }

        return new StealthyAttackSynthesisResult(
            attackExists: false,
            mode: StealthyAttackMode.Possibilistic,
            witnessTrace: Array.Empty<CyberAttackStep>(),
            attackerAutomaton: null,
            reachedUnsafeState: null,
            arenaStates: parents.Count);
    }

    private static StealthyAttackSynthesisResult SynthesizeGuaranteedAttack(
        CyberAttackInternalHelpers.IndexedSystem sys,
        CyberAttackInternalHelpers.NominalObserverData obs,
        bool[] insMask,
        bool[] delMask,
        bool[] actMask,
        List<int>[] replMap,
        bool[] disableMask)
    {
        // Build reachable stealthy arena
        var init = new ArenaState(0, 0, 0);
        var stateIndex = new Dictionary<ArenaState, int> { [init] = 0 };
        var states = new List<ArenaState> { init };
        var queue = new Queue<int>();
        queue.Enqueue(0);

        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            foreach (var (next, _) in GetStealthySuccessors(sys, obs, insMask, delMask, actMask, replMap, states[id]))
            {
                if (!stateIndex.ContainsKey(next))
                {
                    stateIndex[next] = states.Count;
                    states.Add(next);
                    queue.Enqueue(states.Count - 1);
                }
            }
        }

        int n = states.Count;
        var winRank = new int[n];
        for (int i = 0; i < n; i++) winRank[i] = -1;
        var bestStep = new CyberAttackStep[n];
        var bestNext = new int[n];
        for (int i = 0; i < n; i++) bestNext[i] = -1;

        for (int i = 0; i < n; i++)
        {
            if (sys.UnsafePlantStates[states[i].P])
                winRank[i] = 0;
        }

        bool IsStealthyObs(int oIdx, int sIdx, int obsEvIdx, out int nextO, out int nextS)
        {
            nextO = -1;
            nextS = sIdx;
            if (!obs.Transitions[oIdx].TryGetValue(obsEvIdx, out nextO)) return false;
            if (sys.SupervisorAlphabet[obsEvIdx])
            {
                if (!sys.SupTransitions[sIdx].TryGetValue(obsEvIdx, out nextS)) return false;
            }
            return true;
        }

        // Attractor fixed point: compute states from which attacker can force reaching an unsafe state.
        int round = 0;
        bool changed = true;
        while (changed)
        {
            changed = false;
            round++;

            for (int i = 0; i < n; i++)
            {
                if (winRank[i] >= 0) continue;
                var cur = states[i];

                // Option A: Proactive stealthy sensor insertion into a winning state
                bool wonByInsert = false;
                for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
                {
                    if (!insMask[eIdx] || sys.Unobservable[eIdx]) continue;
                    if (IsStealthyObs(cur.O, cur.S, eIdx, out int nextO, out int nextS))
                    {
                        var nextState = new ArenaState(cur.P, nextS, nextO);
                        if (stateIndex.TryGetValue(nextState, out int nid) && winRank[nid] >= 0 && winRank[nid] < round)
                        {
                            winRank[i] = round;
                            bestNext[i] = nid;
                            bestStep[i] = new CyberAttackStep(null, sys.Events[eIdx], CyberAttackKind.SensorInsertion, sys.PlantStates[cur.P], false);
                            wonByInsert = true;
                            changed = true;
                            break;
                        }
                    }
                }
                if (wonByInsert) continue;

                // Option B: Choose an actuator enable/disable + per-event stealthy sensor manipulation policy
                // such that at least one plant event is feasible and EVERY feasible plant event reaches a winning state.
                bool allMandatoryWin = true;
                bool anyFeasibleWin = false;
                int chosenNext = -1;
                CyberAttackStep chosenStep = null;

                foreach (var kv in sys.PlantTransitions[cur.P])
                {
                    int eIdx = kv.Key;
                    int nextP = kv.Value;
                    var ev = sys.Events[eIdx];
                    bool enabledBySup = sys.IsEnabledBySupervisor(cur.S, eIdx);
                    bool canDisable = enabledBySup && ev.IsControllable && disableMask[eIdx];
                    bool canForceEnable = !enabledBySup && ev.IsControllable && actMask[eIdx];

                    if (!enabledBySup && !canForceEnable) continue;

                    // Collect all stealthy sensor outputs the attacker could choose when eIdx fires
                    int winTarget = -1;
                    CyberAttackStep winStep = null;

                    if (sys.Unobservable[eIdx])
                    {
                        int nextS = enabledBySup ? sys.StepSupervisor(cur.S, eIdx) : cur.S;
                        var ns = new ArenaState(nextP, nextS, cur.O);
                        if (stateIndex.TryGetValue(ns, out int nid) && winRank[nid] >= 0 && winRank[nid] < round)
                        {
                            winTarget = nid;
                            winStep = new CyberAttackStep(ev, null, canForceEnable ? CyberAttackKind.ActuatorEnablement : CyberAttackKind.Normal, sys.PlantStates[nextP], false);
                        }
                    }
                    else
                    {
                        if (enabledBySup && IsStealthyObs(cur.O, cur.S, eIdx, out int nextO, out int nextS))
                        {
                            var ns = new ArenaState(nextP, nextS, nextO);
                            if (stateIndex.TryGetValue(ns, out int nid) && winRank[nid] >= 0 && winRank[nid] < round)
                            {
                                winTarget = nid;
                                winStep = new CyberAttackStep(ev, ev, CyberAttackKind.Normal, sys.PlantStates[nextP], false);
                            }
                        }

                        if (winTarget < 0 && delMask[eIdx])
                        {
                            var ns = new ArenaState(nextP, cur.S, cur.O);
                            if (stateIndex.TryGetValue(ns, out int nid) && winRank[nid] >= 0 && winRank[nid] < round)
                            {
                                winTarget = nid;
                                winStep = new CyberAttackStep(ev, null, canForceEnable ? CyberAttackKind.ActuatorEnablement : CyberAttackKind.SensorErasure, sys.PlantStates[nextP], false);
                            }
                        }

                        if (winTarget < 0)
                        {
                            foreach (int replIdx in replMap[eIdx])
                            {
                                if (IsStealthyObs(cur.O, cur.S, replIdx, out int rO, out int rS))
                                {
                                    var ns = new ArenaState(nextP, rS, rO);
                                    if (stateIndex.TryGetValue(ns, out int nid) && winRank[nid] >= 0 && winRank[nid] < round)
                                    {
                                        winTarget = nid;
                                        winStep = new CyberAttackStep(ev, sys.Events[replIdx], CyberAttackKind.SensorReplacement, sys.PlantStates[nextP], false);
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    if (enabledBySup && !canDisable)
                    {
                        // Mandatory plant event: attacker cannot block it, so it MUST have a winning stealthy outcome
                        if (winTarget < 0)
                        {
                            allMandatoryWin = false;
                            break;
                        }
                        anyFeasibleWin = true;
                        if (chosenNext < 0) { chosenNext = winTarget; chosenStep = winStep; }
                    }
                    else if (winTarget >= 0)
                    {
                        // Optional (can be enabled or left enabled if winning, or disabled if losing)
                        anyFeasibleWin = true;
                        if (chosenNext < 0) { chosenNext = winTarget; chosenStep = winStep; }
                    }
                }

                if (allMandatoryWin && anyFeasibleWin)
                {
                    winRank[i] = round;
                    bestNext[i] = chosenNext;
                    bestStep[i] = chosenStep;
                    changed = true;
                }
            }
        }

        if (winRank[0] < 0)
        {
            return new StealthyAttackSynthesisResult(
                attackExists: false,
                mode: StealthyAttackMode.Guaranteed,
                witnessTrace: Array.Empty<CyberAttackStep>(),
                attackerAutomaton: null,
                reachedUnsafeState: null,
                arenaStates: n);
        }

        // Extract a witness trace following the strictly decreasing winRank strategy
        var trace = new List<CyberAttackStep>();
        int walkId = 0;
        while (winRank[walkId] > 0 && bestNext[walkId] >= 0)
        {
            trace.Add(bestStep[walkId]);
            walkId = bestNext[walkId];
        }

        var attackerDfa = BuildWitnessAttackerAutomaton(trace);
        return new StealthyAttackSynthesisResult(
            attackExists: true,
            mode: StealthyAttackMode.Guaranteed,
            witnessTrace: trace,
            attackerAutomaton: attackerDfa,
            reachedUnsafeState: sys.PlantStates[states[walkId].P],
            arenaStates: n);
    }

    private static DFA BuildWitnessAttackerAutomaton(IReadOnlyList<CyberAttackStep> trace)
    {
        var dfaStates = new State[trace.Count + 1];
        for (int i = 0; i <= trace.Count; i++)
            dfaStates[i] = new State($"A{i}", i == trace.Count ? Marking.Marked : Marking.Unmarked);

        var transitions = new List<Transition>();
        for (int i = 0; i < trace.Count; i++)
        {
            var step = trace[i];
            string evName = step.Kind switch
            {
                CyberAttackKind.Normal => step.PlantEvent?.ToString() ?? "normal",
                CyberAttackKind.ActuatorEnablement => $"enable({step.PlantEvent})",
                CyberAttackKind.ActuatorDisablement => $"disable({step.PlantEvent})",
                CyberAttackKind.SensorErasure => $"erase({step.PlantEvent})",
                CyberAttackKind.SensorInsertion => $"insert({step.ObservedEvent})",
                CyberAttackKind.SensorReplacement => $"replace({step.PlantEvent}->{step.ObservedEvent})",
                _ => "step"
            };
            var ev = new Event(evName, Controllability.Uncontrollable);
            transitions.Add(new Transition(dfaStates[i], ev, dfaStates[i + 1]));
        }

        return new DFA(transitions, dfaStates[0], "StealthyAttacker");
    }

    private readonly struct ControlAction
    {
        public readonly bool[] Enabled;
        public readonly int EnabledCount;
        public readonly Dictionary<int, int> ObsSuccessors;

        public ControlAction(bool[] enabled, int enabledCount, Dictionary<int, int> obsSuccessors)
        {
            Enabled = enabled;
            EnabledCount = enabledCount;
            ObsSuccessors = obsSuccessors;
        }
    }

    internal static ResilientSupervisorSynthesisResult SynthesizeAttackResilientSupervisorCore(
        DFA plant,
        IEnumerable<AbstractState> unsafeStates,
        StealthyAttackCapabilities capabilities,
        DFA specification,
        int maxBeliefStates,
        string supervisorName)
    {
        var extraEvents = capabilities.CompromisedSensorInsertions
            .Concat(capabilities.CompromisedSensorDeletions)
            .Concat(capabilities.CompromisedActuators)
            .Concat(capabilities.CompromisedSensorReplacements.Keys)
            .Concat(capabilities.CompromisedSensorReplacements.Values.SelectMany(v => v));

        var sys = CyberAttackInternalHelpers.IndexSystem(
            plant,
            specification,
            unsafeStates,
            capabilities.UnobservableEvents,
            extraEvents);

        bool hasSpec = specification != null;
        int specCount = hasSpec ? sys.SupCount : 1;

        var insMask = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.CompromisedSensorInsertions);
        var delMask = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.CompromisedSensorDeletions);
        var actMask = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.CompromisedActuators);
        var replMap = BuildReplacementIndexMap(sys, capabilities.CompromisedSensorReplacements);

        // Mandatory enabled events: uncontrollable events + actuators the attacker can forcibly enable
        var mandatoryMask = new bool[sys.EventCount];
        for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            mandatoryMask[eIdx] = !sys.Events[eIdx].IsControllable || actMask[eIdx];

        int EncodePair(int p, int k) => p * specCount + k;
        void DecodePair(int code, out int p, out int k)
        {
            p = code / specCount;
            k = code % specCount;
        }

        // Compute unobservable + erasable reach from belief state under control decision gamma.
        // Returns false if any reached plant state is unsafe.
        bool TryComputeSilentClosure(CyberAttackInternalHelpers.StateBitSet belief, bool[] gamma, out HashSet<int> closed)
        {
            closed = new HashSet<int>();
            var q = new Queue<int>();
            foreach (int code in belief.Elements)
            {
                DecodePair(code, out int p, out _);
                if (sys.UnsafePlantStates[p]) return false;
                if (closed.Add(code)) q.Enqueue(code);
            }

            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                DecodePair(cur, out int p, out int k);

                foreach (var kv in sys.PlantTransitions[p])
                {
                    int eIdx = kv.Key;
                    if (!gamma[eIdx]) continue;
                    bool isSilent = sys.Unobservable[eIdx] || delMask[eIdx];
                    if (!isSilent) continue;

                    int nextP = kv.Value;
                    if (sys.UnsafePlantStates[nextP]) return false;

                    int nextK = k;
                    if (hasSpec && sys.Unobservable[eIdx])
                        nextK = sys.StepSupervisor(k, eIdx);

                    int nextCode = EncodePair(nextP, nextK);
                    if (closed.Add(nextCode)) q.Enqueue(nextCode);
                }
            }

            return true;
        }

        // Compute candidate control decisions at belief state
        List<bool[]> GenerateCandidateDecisions(CyberAttackInternalHelpers.StateBitSet belief)
        {
            var reachAll = new HashSet<int>(belief.Elements);
            var rq = new Queue<int>(belief.Elements);
            while (rq.Count > 0)
            {
                int cur = rq.Dequeue();
                DecodePair(cur, out int p, out int k);
                foreach (var kv in sys.PlantTransitions[p])
                {
                    int eIdx = kv.Key;
                    if (sys.Unobservable[eIdx] || delMask[eIdx])
                    {
                        int nextK = (hasSpec && sys.Unobservable[eIdx]) ? sys.StepSupervisor(k, eIdx) : k;
                        int nc = EncodePair(kv.Value, nextK);
                        if (reachAll.Add(nc)) rq.Enqueue(nc);
                    }
                }
            }

            var activeCtrl = new List<int>();
            for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            {
                if (mandatoryMask[eIdx] || !sys.Events[eIdx].IsControllable) continue;
                bool used = false;
                bool specForbidsAll = hasSpec && sys.SupervisorAlphabet[eIdx];
                foreach (int code in reachAll)
                {
                    DecodePair(code, out int p, out int k);
                    if (sys.PlantTransitions[p].ContainsKey(eIdx))
                    {
                        used = true;
                        if (hasSpec && sys.SupTransitions[k].ContainsKey(eIdx))
                            specForbidsAll = false;
                    }
                }
                if (used && !specForbidsAll)
                    activeCtrl.Add(eIdx);
            }

            var candidates = new List<bool[]>();
            if (activeCtrl.Count <= 6)
            {
                int total = 1 << activeCtrl.Count;
                var masks = new List<(int pop, int bits)>(total);
                for (int b = total - 1; b >= 0; b--)
                {
                    int pop = 0;
                    int x = b;
                    while (x != 0) { pop += x & 1; x >>= 1; }
                    masks.Add((pop, b));
                }
                masks.Sort((a, b) => b.pop.CompareTo(a.pop));

                foreach (var (_, bits) in masks)
                {
                    var decision = (bool[])mandatoryMask.Clone();
                    for (int j = 0; j < activeCtrl.Count; j++)
                    {
                        if (((bits >> j) & 1) != 0)
                            decision[activeCtrl[j]] = true;
                    }
                    candidates.Add(decision);
                }
            }
            else
            {
                var full = (bool[])mandatoryMask.Clone();
                foreach (int eIdx in activeCtrl) full[eIdx] = true;
                candidates.Add(full);

                foreach (int drop in activeCtrl)
                {
                    var sub = (bool[])full.Clone();
                    sub[drop] = false;
                    candidates.Add(sub);
                }

                var pruned = (bool[])full.Clone();
                foreach (int eIdx in activeCtrl)
                {
                    if (sys.Unobservable[eIdx] || delMask[eIdx])
                    {
                        foreach (int code in reachAll)
                        {
                            DecodePair(code, out int p, out _);
                            if (sys.PlantTransitions[p].TryGetValue(eIdx, out int np) && sys.UnsafePlantStates[np])
                            {
                                pruned[eIdx] = false;
                                break;
                            }
                        }
                    }
                }
                candidates.Add(pruned);
                candidates.Add((bool[])mandatoryMask.Clone());
            }

            return candidates;
        }

        // Build belief-state safety game arena
        var initBelief = new CyberAttackInternalHelpers.StateBitSet(new[] { EncodePair(0, 0) });
        var beliefIndex = new Dictionary<CyberAttackInternalHelpers.StateBitSet, int> { [initBelief] = 0 };
        var beliefs = new List<CyberAttackInternalHelpers.StateBitSet> { initBelief };
        var beliefActions = new List<List<ControlAction>> { new List<ControlAction>() };
        var bq = new Queue<int>();
        bq.Enqueue(0);

        bool truncated = false;

        int GetOrAddBelief(CyberAttackInternalHelpers.StateBitSet set)
        {
            if (beliefIndex.TryGetValue(set, out int id)) return id;
            if (beliefs.Count >= maxBeliefStates)
            {
                truncated = true;
                return -1;
            }
            id = beliefs.Count;
            beliefIndex[set] = id;
            beliefs.Add(set);
            beliefActions.Add(new List<ControlAction>());
            bq.Enqueue(id);
            return id;
        }

        while (bq.Count > 0)
        {
            int bid = bq.Dequeue();
            var belief = beliefs[bid];
            var decisions = GenerateCandidateDecisions(belief);

            foreach (var gamma in decisions)
            {
                if (!TryComputeSilentClosure(belief, gamma, out var closed))
                    continue;

                // Determine observable events that can legitimately occur from closed under gamma
                var legitimateObs = new HashSet<int>();
                foreach (int code in closed)
                {
                    DecodePair(code, out int p, out int k);
                    foreach (var kv in sys.PlantTransitions[p])
                    {
                        int eIdx = kv.Key;
                        if (sys.Unobservable[eIdx] || !gamma[eIdx]) continue;
                        if (hasSpec && sys.SupervisorAlphabet[eIdx] && !sys.SupTransitions[k].ContainsKey(eIdx))
                            continue;
                        legitimateObs.Add(eIdx);
                    }
                }

                // For each legitimate observable event o, compute worst-case post-observation belief under all stealthy attacks
                var obsSucc = new Dictionary<int, int>();
                bool actionValid = true;
                foreach (int oIdx in legitimateObs)
                {
                    var nextSet = new HashSet<int>();

                    foreach (int code in closed)
                    {
                        DecodePair(code, out int p, out int k);
                        int nextK = hasSpec ? sys.StepSupervisor(k, oIdx) : 0;

                        // 1. Real occurrence of oIdx
                        if (sys.PlantTransitions[p].TryGetValue(oIdx, out int nextP))
                        {
                            if (sys.UnsafePlantStates[nextP]) { actionValid = false; break; }
                            nextSet.Add(EncodePair(nextP, nextK));
                        }

                        // 2. Sensor insertion of oIdx
                        if (insMask[oIdx])
                        {
                            if (sys.UnsafePlantStates[p]) { actionValid = false; break; }
                            nextSet.Add(EncodePair(p, nextK));
                        }

                        // 3. Sensor replacement e -> oIdx
                        foreach (var kv in sys.PlantTransitions[p])
                        {
                            int realEv = kv.Key;
                            if (!gamma[realEv] || sys.Unobservable[realEv]) continue;
                            if (replMap[realEv].Contains(oIdx))
                            {
                                int rNextP = kv.Value;
                                if (sys.UnsafePlantStates[rNextP]) { actionValid = false; break; }
                                nextSet.Add(EncodePair(rNextP, nextK));
                            }
                        }

                        if (!actionValid) break;
                    }

                    if (!actionValid) break;

                    var nextBelief = new CyberAttackInternalHelpers.StateBitSet(nextSet);
                    int nextBid = GetOrAddBelief(nextBelief);
                    if (nextBid < 0)
                    {
                        actionValid = false;
                        break;
                    }
                    obsSucc[oIdx] = nextBid;
                }

                if (!actionValid) continue;

                int enabledCount = 0;
                for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
                    if (gamma[eIdx]) enabledCount++;

                beliefActions[bid].Add(new ControlAction(gamma, enabledCount, obsSucc));
            }
        }

        // Greatest fixed point: prune belief states with no winning control action
        int totalBeliefs = beliefs.Count;
        var winning = new bool[totalBeliefs];
        for (int i = 0; i < totalBeliefs; i++)
            winning[i] = beliefActions[i].Count > 0;

        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < totalBeliefs; i++)
            {
                if (!winning[i]) continue;
                bool hasWinningAction = false;
                foreach (var act in beliefActions[i])
                {
                    bool allWin = true;
                    foreach (var kv in act.ObsSuccessors)
                    {
                        if (!winning[kv.Value]) { allWin = false; break; }
                    }
                    if (allWin) { hasWinningAction = true; break; }
                }
                if (!hasWinningAction)
                {
                    winning[i] = false;
                    changed = true;
                }
            }
        }

        int winningCount = winning.Count(w => w);
        if (!winning[0])
        {
            string msg = truncated
                ? $"No resilient supervisor found within the {maxBeliefStates}-state belief limit."
                : "No attack-resilient supervisor exists for the given plant, unsafe states, and attacker capabilities.";
            return new ResilientSupervisorSynthesisResult(false, null, totalBeliefs, winningCount, msg);
        }

        // Emit maximally permissive winning supervisor DFA starting from belief 0
        var dfaStateMap = new Dictionary<int, State>();
        var emitQueue = new Queue<int>();
        var dfaTransitions = new List<Transition>();

        State GetOrCreateSupState(int bid)
        {
            if (!dfaStateMap.TryGetValue(bid, out var st))
            {
                bool marked = beliefs[bid].Elements.Any(code =>
                {
                    DecodePair(code, out int p, out _);
                    return sys.PlantStates[p].IsMarked;
                });
                st = new State($"R{bid}", marked ? Marking.Marked : Marking.Unmarked);
                dfaStateMap[bid] = st;
                emitQueue.Enqueue(bid);
            }
            return st;
        }

        var initSupState = GetOrCreateSupState(0);
        while (emitQueue.Count > 0)
        {
            int bid = emitQueue.Dequeue();
            var curSupState = dfaStateMap[bid];

            // Pick the winning action with the maximum number of enabled events
            ControlAction best = default;
            int bestScore = -1;
            foreach (var act in beliefActions[bid])
            {
                bool allWin = true;
                foreach (var kv in act.ObsSuccessors)
                {
                    if (!winning[kv.Value]) { allWin = false; break; }
                }
                if (allWin && act.EnabledCount > bestScore)
                {
                    bestScore = act.EnabledCount;
                    best = act;
                }
            }

            // Unobservable enabled events get self-loops
            for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            {
                if (sys.Unobservable[eIdx] && best.Enabled[eIdx])
                    dfaTransitions.Add(new Transition(curSupState, sys.Events[eIdx], curSupState));
            }

            // Observable transitions follow the winning belief successor
            foreach (var kv in best.ObsSuccessors)
            {
                var targetState = GetOrCreateSupState(kv.Value);
                dfaTransitions.Add(new Transition(curSupState, sys.Events[kv.Key], targetState));
            }
        }

        var supDfa = new DFA(dfaTransitions, initSupState, supervisorName, sys.Events);
        return new ResilientSupervisorSynthesisResult(
            success: true,
            resilientSupervisor: supDfa,
            exploredBeliefStates: totalBeliefs,
            winningBeliefStates: winningCount,
            message: $"Synthesized resilient supervisor with {dfaStateMap.Count} state(s).");
    }
}
