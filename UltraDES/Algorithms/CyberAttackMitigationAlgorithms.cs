using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Classifies an event step in an attacked discrete-event system execution trace.
/// </summary>
public enum CyberAttackKind
{
    /// <summary>A nominal, uncorrupted plant and sensor event.</summary>
    Normal,

    /// <summary>An actuator enablement attack forcing a supervisor-disabled controllable event to occur.</summary>
    ActuatorEnablement,

    /// <summary>An actuator disablement attack suppressing a supervisor-enabled controllable event.</summary>
    ActuatorDisablement,

    /// <summary>A sensor erasure (deletion) attack hiding an observable plant event from the supervisor.</summary>
    SensorErasure,

    /// <summary>A sensor insertion attack injecting a fabricated observable event into the supervisor channel.</summary>
    SensorInsertion,

    /// <summary>A sensor replacement attack substituting an observable plant event with a different observation.</summary>
    SensorReplacement
}

/// <summary>
/// Selects the verification algorithm used to test GF-safe controllability.
/// </summary>
public enum GfSafeVerificationMethod
{
    /// <summary>
    /// Polynomial-time twin-plant verifier comparing attacked runs against nominal closed-loop runs with matching observations.
    /// </summary>
    Verifier,

    /// <summary>
    /// Explicit diagnoser (subset-construction observer) tracking attack certainty and post-detection uncontrollable reach.
    /// </summary>
    Diagnoser
}

/// <summary>
/// Specifies the attacker capabilities and observation structure for cyber-attack detection and GF-safe controllability analysis.
/// </summary>
/// <remarks>
/// Models the three attack classes studied in L. K. Carvalho, Y.-C. Wu, R. Kwong and S. Lafortune,
/// "Detection and mitigation of classes of attacks in supervisory control systems", Automatica 97, 121-133, 2018.
/// </remarks>
public sealed class CyberAttackCapabilities
{
    /// <summary>
    /// Initializes a new <see cref="CyberAttackCapabilities"/> instance.
    /// </summary>
    /// <param name="unobservableEvents">Events unobservable to the supervisor and intrusion detector, or <c>null</c> if all events are observable.</param>
    /// <param name="vulnerableActuators">Controllable events susceptible to forced actuator enablement attacks, or <c>null</c> for none.</param>
    /// <param name="erasableSensors">Observable events whose sensor readings can be erased by the attacker, or <c>null</c> for none.</param>
    /// <param name="insertableSensors">Observable events whose sensor readings can be fabricated and inserted by the attacker, or <c>null</c> for none.</param>
    /// <exception cref="ArgumentException">Thrown when any collection contains <c>null</c> or <see cref="Epsilon"/>.</exception>
    public CyberAttackCapabilities(
        IEnumerable<AbstractEvent> unobservableEvents = null,
        IEnumerable<AbstractEvent> vulnerableActuators = null,
        IEnumerable<AbstractEvent> erasableSensors = null,
        IEnumerable<AbstractEvent> insertableSensors = null)
    {
        UnobservableEvents = CyberAttackInternalHelpers.ToReadOnlyEventSet(unobservableEvents, nameof(unobservableEvents));
        VulnerableActuators = CyberAttackInternalHelpers.ToReadOnlyEventSet(vulnerableActuators, nameof(vulnerableActuators));
        ErasableSensors = CyberAttackInternalHelpers.ToReadOnlyEventSet(erasableSensors, nameof(erasableSensors));
        InsertableSensors = CyberAttackInternalHelpers.ToReadOnlyEventSet(insertableSensors, nameof(insertableSensors));
    }

    /// <summary>Gets the set of events unobservable to the supervisor and intrusion detector.</summary>
    public IReadOnlyCollection<AbstractEvent> UnobservableEvents { get; }

    /// <summary>Gets the set of controllable events vulnerable to actuator enablement attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> VulnerableActuators { get; }

    /// <summary>Gets the set of observable events vulnerable to sensor erasure attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> ErasableSensors { get; }

    /// <summary>Gets the set of observable events vulnerable to sensor insertion attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> InsertableSensors { get; }
}

/// <summary>
/// Represents a single transition step in a cyber-attack counterexample or witness trace.
/// </summary>
public sealed class CyberAttackStep
{
    /// <summary>
    /// Initializes a new <see cref="CyberAttackStep"/>.
    /// </summary>
    /// <param name="plantEvent">The event executed by the plant, or <c>null</c> for a pure sensor insertion.</param>
    /// <param name="observedEvent">The event observed by the supervisor/detector, or <c>null</c> if unobservable or erased.</param>
    /// <param name="kind">The classification of this step.</param>
    /// <param name="targetPlantState">The resulting plant state after this step.</param>
    /// <param name="attackDetected"><c>true</c> if this step triggers or occurs after attack detection; otherwise <c>false</c>.</param>
    public CyberAttackStep(
        AbstractEvent plantEvent,
        AbstractEvent observedEvent,
        CyberAttackKind kind,
        AbstractState targetPlantState,
        bool attackDetected = false)
    {
        PlantEvent = plantEvent;
        ObservedEvent = observedEvent;
        Kind = kind;
        TargetPlantState = targetPlantState ?? throw new ArgumentNullException(nameof(targetPlantState));
        AttackDetected = attackDetected;
    }

    /// <summary>Gets the event executed by the plant, or <c>null</c> for a pure sensor insertion.</summary>
    public AbstractEvent PlantEvent { get; }

    /// <summary>Gets the event observed by the supervisor, or <c>null</c> if silent or erased.</summary>
    public AbstractEvent ObservedEvent { get; }

    /// <summary>Gets the attack classification of this step.</summary>
    public CyberAttackKind Kind { get; }

    /// <summary>Gets the plant state reached after this step.</summary>
    public AbstractState TargetPlantState { get; }

    /// <summary>Gets a value indicating whether the intrusion detector has detected an attack at or before this step.</summary>
    public bool AttackDetected { get; }

    /// <summary>Returns a readable summary of this step.</summary>
    public override string ToString()
    {
        var p = PlantEvent?.ToString() ?? "eps";
        var o = ObservedEvent?.ToString() ?? "eps";
        var det = AttackDetected ? " [DETECTED]" : string.Empty;
        return $"{Kind}: plant={p}, obs={o} -> {TargetPlantState}{det}";
    }
}

/// <summary>
/// Holds the attacked closed-loop automaton and auxiliary structures constructed by
/// <see cref="CyberAttackMitigationAlgorithms.BuildAttackedSystemModel"/>.
/// </summary>
public sealed class AttackedSystemModel
{
    internal AttackedSystemModel(
        DFA automaton,
        IReadOnlyCollection<AbstractEvent> attackEvents,
        IReadOnlyCollection<AbstractEvent> unobservableEvents,
        IReadOnlyCollection<AbstractState> unsafeStates,
        IReadOnlyCollection<AbstractState> detectedStates,
        DFA nominalClosedLoop,
        DFA nominalObserver)
    {
        Automaton = automaton;
        AttackEvents = attackEvents;
        UnobservableEvents = unobservableEvents;
        UnsafeStates = unsafeStates;
        DetectedStates = detectedStates;
        NominalClosedLoop = nominalClosedLoop;
        NominalObserver = nominalObserver;
    }

    /// <summary>Gets the attacked closed-loop deterministic finite automaton.</summary>
    public DFA Automaton { get; }

    /// <summary>Gets the distinct attack events introduced into <see cref="Automaton"/>.</summary>
    public IReadOnlyCollection<AbstractEvent> AttackEvents { get; }

    /// <summary>Gets the events of <see cref="Automaton"/> that are unobservable to the detector.</summary>
    public IReadOnlyCollection<AbstractEvent> UnobservableEvents { get; }

    /// <summary>Gets the states of <see cref="Automaton"/> whose plant component lies in the unsafe state set.</summary>
    public IReadOnlyCollection<AbstractState> UnsafeStates { get; }

    /// <summary>Gets the states of <see cref="Automaton"/> where an attack has been detected.</summary>
    public IReadOnlyCollection<AbstractState> DetectedStates { get; }

    /// <summary>Gets the nominal (unattacked) closed-loop automaton <c>S / G</c>.</summary>
    public DFA NominalClosedLoop { get; }

    /// <summary>Gets the deterministic observer of the nominal closed-loop language <c>P_o(L(S / G))</c>.</summary>
    public DFA NominalObserver { get; }
}

/// <summary>
/// Reports the outcome of a GF-safe controllability verification check.
/// </summary>
public sealed class GfSafeControllabilityResult
{
    internal GfSafeControllabilityResult(
        bool isGfSafeControllable,
        GfSafeVerificationMethod method,
        IReadOnlyList<CyberAttackStep> counterexampleTrace,
        AbstractState reachedUnsafeState,
        int exploredStates)
    {
        IsGfSafeControllable = isGfSafeControllable;
        Method = method;
        CounterexampleTrace = counterexampleTrace;
        ReachedUnsafeState = reachedUnsafeState;
        ExploredStates = exploredStates;
    }

    /// <summary>
    /// Gets a value indicating whether the supervised system is GF-safe controllable under the given attack capabilities.
    /// </summary>
    public bool IsGfSafeControllable { get; }

    /// <summary>Gets the verification method that produced this result.</summary>
    public GfSafeVerificationMethod Method { get; }

    /// <summary>
    /// Gets a counterexample attack trace reaching an unsafe state when <see cref="IsGfSafeControllable"/> is <c>false</c>;
    /// otherwise an empty list.
    /// </summary>
    public IReadOnlyList<CyberAttackStep> CounterexampleTrace { get; }

    /// <summary>
    /// Gets the unsafe plant state reached by <see cref="CounterexampleTrace"/>, or <c>null</c> when safe.
    /// </summary>
    public AbstractState ReachedUnsafeState { get; }

    /// <summary>Gets the number of verifier or diagnoser states explored during verification.</summary>
    public int ExploredStates { get; }
}

/// <summary>
/// Stateful online intrusion detector and disable-all mitigation controller for a supervised discrete-event system.
/// </summary>
/// <remarks>
/// Tracks the observed event sequence against the nominal closed-loop observer <c>Obs(S / G)</c> and supervisor <c>S</c>.
/// As soon as an observation falls outside <c>P_o(L(S / G))</c> or is disabled by <c>S</c>, <see cref="AttackDetected"/>
/// becomes <c>true</c> and <see cref="CurrentEnabledEvents"/> disables all controllable events, leaving only
/// uncontrollable events enabled (Carvalho, Wu, Kwong &amp; Lafortune, Automatica 2018).
/// </remarks>
public sealed class OnlineAttackDetector
{
    private readonly CyberAttackInternalHelpers.IndexedSystem _sys;
    private readonly CyberAttackInternalHelpers.NominalObserverData _obs;
    private readonly AbstractEvent[] _uncontrollableEvents;
    private int _currentObsState;
    private int _currentSupState;

    internal OnlineAttackDetector(
        CyberAttackInternalHelpers.IndexedSystem sys,
        CyberAttackInternalHelpers.NominalObserverData obs)
    {
        _sys = sys;
        _obs = obs;
        _uncontrollableEvents = sys.Events.Where(e => !e.IsControllable).ToArray();
        Reset();
    }

    /// <summary>Gets a value indicating whether an attack has been detected.</summary>
    public bool AttackDetected { get; private set; }

    /// <summary>
    /// Gets the set of events currently enabled by the detector-supervisor defense strategy.
    /// </summary>
    /// <remarks>
    /// Before detection, returns the events enabled by the nominal supervisor at its current state.
    /// Once <see cref="AttackDetected"/> is <c>true</c>, all controllable events are disabled and only
    /// uncontrollable events remain enabled.
    /// </remarks>
    public IReadOnlyCollection<AbstractEvent> CurrentEnabledEvents
    {
        get
        {
            if (AttackDetected)
                return Array.AsReadOnly(_uncontrollableEvents);

            var enabled = new List<AbstractEvent>();
            for (int eIdx = 0; eIdx < _sys.EventCount; eIdx++)
            {
                if (_sys.IsEnabledBySupervisor(_currentSupState, eIdx))
                    enabled.Add(_sys.Events[eIdx]);
            }
            return enabled.AsReadOnly();
        }
    }

    /// <summary>
    /// Processes a newly observed event and updates the intrusion detection state.
    /// </summary>
    /// <param name="observedEvent">The observable event received from the sensor channel.</param>
    /// <returns><c>true</c> if an attack is now detected; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="observedEvent"/> is <c>null</c>.</exception>
    public bool Observe(AbstractEvent observedEvent)
    {
        if (observedEvent == null) throw new ArgumentNullException(nameof(observedEvent));
        if (AttackDetected) return true;

        if (!_sys.EventIndex.TryGetValue(observedEvent, out int eIdx))
        {
            AttackDetected = true;
            return true;
        }

        if (_sys.Unobservable[eIdx])
            return false;

        if (!_obs.Transitions[_currentObsState].TryGetValue(eIdx, out int nextObs))
        {
            AttackDetected = true;
            return true;
        }

        if (_sys.SupervisorAlphabet[eIdx])
        {
            if (!_sys.SupTransitions[_currentSupState].TryGetValue(eIdx, out int nextSup))
            {
                AttackDetected = true;
                return true;
            }
            _currentSupState = nextSup;
        }

        _currentObsState = nextObs;
        return false;
    }

    /// <summary>Resets the online detector back to the initial state with no attack detected.</summary>
    public void Reset()
    {
        _currentObsState = 0;
        _currentSupState = 0;
        AttackDetected = false;
    }
}

/// <summary>
/// Implements attack modeling, online intrusion detection, and GF-safe controllability verification for discrete-event systems.
/// </summary>
/// <remarks>
/// Reference: L. K. Carvalho, Y.-C. Wu, R. Kwong and S. Lafortune,
/// "Detection and mitigation of classes of attacks in supervisory control systems",
/// Automatica 97, 121-133, 2018. doi:10.1016/j.automatica.2018.07.017 (arXiv:1807.04889).
/// </remarks>
public static class CyberAttackMitigationAlgorithms
{
    /// <summary>
    /// Constructs the attacked closed-loop system model incorporating vulnerable actuator enablement,
    /// sensor erasure, and sensor insertion attacks, together with nominal detection and disable-all mitigation.
    /// </summary>
    /// <param name="plant">The uncontrolled plant automaton <c>G</c>.</param>
    /// <param name="supervisor">The nominal supervisor automaton <c>S</c>.</param>
    /// <param name="unsafeStates">The set of unsafe plant states <c>Q_unsafe</c>.</param>
    /// <param name="capabilities">The attacker's actuator and sensor compromise capabilities.</param>
    /// <returns>An <see cref="AttackedSystemModel"/> containing the attacked DFA and nominal observer.</returns>
    /// <exception cref="ArgumentNullException">Thrown when any required argument is <c>null</c>.</exception>
    public static AttackedSystemModel BuildAttackedSystemModel(
        this DFA plant,
        DFA supervisor,
        IEnumerable<AbstractState> unsafeStates,
        CyberAttackCapabilities capabilities)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        if (unsafeStates == null) throw new ArgumentNullException(nameof(unsafeStates));
        if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));

        var sys = CyberAttackInternalHelpers.IndexSystem(
            plant,
            supervisor,
            unsafeStates,
            capabilities.UnobservableEvents,
            capabilities.VulnerableActuators
                .Concat(capabilities.ErasableSensors)
                .Concat(capabilities.InsertableSensors));

        var obs = CyberAttackInternalHelpers.BuildNominalObserver(sys);
        var vulnAct = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.VulnerableActuators);
        var erasable = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.ErasableSensors);
        var insertable = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.InsertableSensors);

        var actAttackEvents = new Dictionary<int, Event>();
        var eraseAttackEvents = new Dictionary<int, Event>();
        var actEraseAttackEvents = new Dictionary<int, Event>();
        var insertAttackEvents = new Dictionary<int, Event>();
        var attackEventSet = new HashSet<AbstractEvent>();
        var unobsInModel = new HashSet<AbstractEvent>();

        for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
        {
            if (sys.Unobservable[eIdx])
                unobsInModel.Add(sys.Events[eIdx]);
        }

        Event GetActEvent(int eIdx)
        {
            if (!actAttackEvents.TryGetValue(eIdx, out var ev))
            {
                ev = new Event($"{sys.Events[eIdx]}_a", Controllability.Uncontrollable);
                actAttackEvents[eIdx] = ev;
                attackEventSet.Add(ev);
                if (sys.Unobservable[eIdx]) unobsInModel.Add(ev);
            }
            return ev;
        }

        Event GetEraseEvent(int eIdx)
        {
            if (!eraseAttackEvents.TryGetValue(eIdx, out var ev))
            {
                ev = new Event($"{sys.Events[eIdx]}_e", Controllability.Uncontrollable);
                eraseAttackEvents[eIdx] = ev;
                attackEventSet.Add(ev);
                unobsInModel.Add(ev);
            }
            return ev;
        }

        Event GetActEraseEvent(int eIdx)
        {
            if (!actEraseAttackEvents.TryGetValue(eIdx, out var ev))
            {
                ev = new Event($"{sys.Events[eIdx]}_ae", Controllability.Uncontrollable);
                actEraseAttackEvents[eIdx] = ev;
                attackEventSet.Add(ev);
                unobsInModel.Add(ev);
            }
            return ev;
        }

        Event GetInsertEvent(int eIdx)
        {
            if (!insertAttackEvents.TryGetValue(eIdx, out var ev))
            {
                ev = new Event($"{sys.Events[eIdx]}_i", Controllability.Uncontrollable);
                insertAttackEvents[eIdx] = ev;
                attackEventSet.Add(ev);
            }
            return ev;
        }

        // State key: (pIdx, sIdx, obsIdx, attacked) where obsIdx == -1 means detected.
        var stateMap = new Dictionary<(int p, int s, int o, bool f), State>();
        var queue = new Queue<(int p, int s, int o, bool f)>();
        var transitions = new List<Transition>();
        var unsafeModelStates = new List<AbstractState>();
        var detectedModelStates = new List<AbstractState>();

        State GetOrCreateState((int p, int s, int o, bool f) key)
        {
            if (!stateMap.TryGetValue(key, out var st))
            {
                var pState = sys.PlantStates[key.p];
                var marking = pState.Marking;
                string label = key.o < 0
                    ? $"({pState},D)"
                    : $"({pState},{sys.SupStates[key.s]},O{key.o},{(key.f ? "F" : "N")})";
                st = new State(label, marking);
                stateMap[key] = st;
                queue.Enqueue(key);
                if (sys.UnsafePlantStates[key.p]) unsafeModelStates.Add(st);
                if (key.o < 0) detectedModelStates.Add(st);
            }
            return st;
        }

        var initKey = (0, 0, 0, false);
        var initState = GetOrCreateState(initKey);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            var curState = stateMap[cur];

            if (cur.o < 0)
            {
                // Attack detected: defense disables all controllable events; only uncontrollable events occur.
                foreach (var kv in sys.PlantTransitions[cur.p])
                {
                    int eIdx = kv.Key;
                    if (!sys.Events[eIdx].IsControllable)
                    {
                        var nextKey = (kv.Value, cur.s, -1, true);
                        transitions.Add(new Transition(curState, sys.Events[eIdx], GetOrCreateState(nextKey)));
                    }
                }
                continue;
            }

            // 1. Real plant events (normal, actuator enablement, sensor erasure, combined enablement + erasure)
            foreach (var kv in sys.PlantTransitions[cur.p])
            {
                int eIdx = kv.Key;
                int nextP = kv.Value;
                var ev = sys.Events[eIdx];
                bool isUnobs = sys.Unobservable[eIdx];
                bool enabledBySup = sys.IsEnabledBySupervisor(cur.s, eIdx);

                if (enabledBySup)
                {
                    // Normal execution
                    if (isUnobs)
                    {
                        int nextS = sys.StepSupervisor(cur.s, eIdx);
                        var nextKey = (nextP, nextS, cur.o, cur.f);
                        transitions.Add(new Transition(curState, ev, GetOrCreateState(nextKey)));
                    }
                    else
                    {
                        bool obsValid = obs.Transitions[cur.o].TryGetValue(eIdx, out int nextO);
                        bool supValid = !sys.SupervisorAlphabet[eIdx] || sys.SupTransitions[cur.s].ContainsKey(eIdx);
                        int nextS = supValid ? sys.StepSupervisor(cur.s, eIdx) : cur.s;
                        var nextKey = (obsValid && supValid)
                            ? (nextP, nextS, nextO, cur.f)
                            : (nextP, cur.s, -1, true);
                        transitions.Add(new Transition(curState, ev, GetOrCreateState(nextKey)));

                        // Sensor erasure attack on enabled observable event
                        if (erasable[eIdx])
                        {
                            var eraseKey = (nextP, cur.s, cur.o, true);
                            transitions.Add(new Transition(curState, GetEraseEvent(eIdx), GetOrCreateState(eraseKey)));
                        }
                    }
                }
                else if (ev.IsControllable && vulnAct[eIdx])
                {
                    // Actuator enablement attack on supervisor-disabled controllable event
                    if (isUnobs)
                    {
                        var actKey = (nextP, cur.s, cur.o, true);
                        transitions.Add(new Transition(curState, GetActEvent(eIdx), GetOrCreateState(actKey)));
                    }
                    else
                    {
                        // Observable disabled event occurs -> supervisor immediately detects attack
                        var detKey = (nextP, cur.s, -1, true);
                        transitions.Add(new Transition(curState, GetActEvent(eIdx), GetOrCreateState(detKey)));

                        // Combined actuator enablement + sensor erasure stays stealthy
                        if (erasable[eIdx])
                        {
                            var actEraseKey = (nextP, cur.s, cur.o, true);
                            transitions.Add(new Transition(curState, GetActEraseEvent(eIdx), GetOrCreateState(actEraseKey)));
                        }
                    }
                }
            }

            // 2. Sensor insertion attacks
            for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            {
                if (!insertable[eIdx] || sys.Unobservable[eIdx]) continue;

                bool obsValid = obs.Transitions[cur.o].TryGetValue(eIdx, out int nextO);
                bool supValid = !sys.SupervisorAlphabet[eIdx] || sys.SupTransitions[cur.s].ContainsKey(eIdx);
                var insKey = (obsValid && supValid)
                    ? (cur.p, sys.StepSupervisor(cur.s, eIdx), nextO, true)
                    : (cur.p, cur.s, -1, true);
                transitions.Add(new Transition(curState, GetInsertEvent(eIdx), GetOrCreateState(insKey)));
            }
        }

        var attackedDfa = new DFA(transitions, initState, $"Attacked({plant.Name},{supervisor.Name})");
        return new AttackedSystemModel(
            attackedDfa,
            attackEventSet.ToArray(),
            unobsInModel.ToArray(),
            unsafeModelStates.ToArray(),
            detectedModelStates.ToArray(),
            obs.NominalClosedLoop,
            obs.ObserverAutomaton);
    }

    /// <summary>
    /// Creates a stateful online intrusion detector and disable-all mitigation controller for <c>(plant, supervisor)</c>.
    /// </summary>
    /// <param name="plant">The plant automaton <c>G</c>.</param>
    /// <param name="supervisor">The nominal supervisor automaton <c>S</c>.</param>
    /// <param name="unobservableEvents">The set of unobservable events, or <c>null</c> if all events are observable.</param>
    /// <returns>A configured <see cref="OnlineAttackDetector"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plant"/> or <paramref name="supervisor"/> is <c>null</c>.</exception>
    public static OnlineAttackDetector CreateOnlineAttackDetector(
        this DFA plant,
        DFA supervisor,
        IEnumerable<AbstractEvent> unobservableEvents = null)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));

        var sys = CyberAttackInternalHelpers.IndexSystem(
            plant,
            supervisor,
            Array.Empty<AbstractState>(),
            unobservableEvents,
            Array.Empty<AbstractEvent>());
        var obs = CyberAttackInternalHelpers.BuildNominalObserver(sys);
        return new OnlineAttackDetector(sys, obs);
    }

    /// <summary>
    /// Verifies whether the supervised system <c>(plant, supervisor)</c> is GF-safe controllable under the specified
    /// attack capabilities, using either the polynomial-time verifier or the explicit diagnoser.
    /// </summary>
    /// <param name="plant">The plant automaton <c>G</c>.</param>
    /// <param name="supervisor">The nominal supervisor automaton <c>S</c>.</param>
    /// <param name="unsafeStates">The set of unsafe plant states <c>Q_unsafe</c>.</param>
    /// <param name="capabilities">The attacker's actuator and sensor compromise capabilities.</param>
    /// <param name="method">The verification method (<see cref="GfSafeVerificationMethod.Verifier"/> or <see cref="GfSafeVerificationMethod.Diagnoser"/>).</param>
    /// <returns>
    /// A <see cref="GfSafeControllabilityResult"/> indicating whether the system is GF-safe controllable and,
    /// if not, providing a concrete counterexample attack trace reaching an unsafe state.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when any required argument is <c>null</c>.</exception>
    public static GfSafeControllabilityResult IsGfSafeControllable(
        this DFA plant,
        DFA supervisor,
        IEnumerable<AbstractState> unsafeStates,
        CyberAttackCapabilities capabilities,
        GfSafeVerificationMethod method = GfSafeVerificationMethod.Verifier)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        if (unsafeStates == null) throw new ArgumentNullException(nameof(unsafeStates));
        if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));

        var sys = CyberAttackInternalHelpers.IndexSystem(
            plant,
            supervisor,
            unsafeStates,
            capabilities.UnobservableEvents,
            capabilities.VulnerableActuators
                .Concat(capabilities.ErasableSensors)
                .Concat(capabilities.InsertableSensors));

        var vulnAct = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.VulnerableActuators);
        var erasable = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.ErasableSensors);
        var insertable = CyberAttackInternalHelpers.BuildEventMask(sys, capabilities.InsertableSensors);
        var ucReach = CyberAttackInternalHelpers.ComputeUncontrollableBackwardReach(sys);

        return method == GfSafeVerificationMethod.Diagnoser
            ? VerifyGfSafeByDiagnoser(sys, vulnAct, erasable, insertable, ucReach)
            : VerifyGfSafeByVerifier(sys, vulnAct, erasable, insertable, ucReach);
    }

    private readonly struct VerifierKey : IEquatable<VerifierKey>
    {
        public readonly int Ap;
        public readonly int As;
        public readonly bool Attacked;
        public readonly int Np;
        public readonly int Ns;

        public VerifierKey(int ap, int @as, bool attacked, int np, int ns)
        {
            Ap = ap;
            As = @as;
            Attacked = attacked;
            Np = np;
            Ns = ns;
        }

        public bool Equals(VerifierKey other) =>
            Ap == other.Ap && As == other.As && Attacked == other.Attacked && Np == other.Np && Ns == other.Ns;

        public override bool Equals(object obj) => obj is VerifierKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Ap, As, Attacked, Np, Ns);
    }

    private sealed class VerifierParent
    {
        public readonly VerifierKey Prev;
        public readonly CyberAttackStep Step;

        public VerifierParent(VerifierKey prev, CyberAttackStep step)
        {
            Prev = prev;
            Step = step;
        }
    }

    private static GfSafeControllabilityResult VerifyGfSafeByVerifier(
        CyberAttackInternalHelpers.IndexedSystem sys,
        bool[] vulnAct,
        bool[] erasable,
        bool[] insertable,
        CyberAttackInternalHelpers.UncontrollableReach ucReach)
    {
        var init = new VerifierKey(0, 0, false, 0, 0);
        var parents = new Dictionary<VerifierKey, VerifierParent> { [init] = null };
        var queue = new Queue<VerifierKey>();
        queue.Enqueue(init);

        if (ucReach.IsBad[0])
        {
            var suffix = CyberAttackInternalHelpers.BuildUncontrollableSuffix(sys, ucReach, 0, detected: false);
            var reached = suffix.Count > 0 ? suffix[suffix.Count - 1].TargetPlantState : sys.PlantStates[0];
            return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Verifier, suffix, reached, 1);
        }

        List<CyberAttackStep> Reconstruct(VerifierKey key, CyberAttackStep finalStep, int plantStateForSuffix, bool detectedAtFinal)
        {
            var stack = new Stack<CyberAttackStep>();
            var cur = key;
            while (parents.TryGetValue(cur, out var p) && p != null)
            {
                if (p.Step != null) stack.Push(p.Step);
                cur = p.Prev;
            }
            var trace = new List<CyberAttackStep>(stack);
            if (finalStep != null) trace.Add(finalStep);
            var suffix = CyberAttackInternalHelpers.BuildUncontrollableSuffix(sys, ucReach, plantStateForSuffix, detectedAtFinal);
            trace.AddRange(suffix);
            return trace;
        }

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();

            // 1. Nominal unobservable moves (advance nominal twin without changing attacked copy)
            foreach (var kv in sys.PlantTransitions[cur.Np])
            {
                int eIdx = kv.Key;
                if (!sys.Unobservable[eIdx]) continue;
                if (!sys.IsEnabledBySupervisor(cur.Ns, eIdx)) continue;
                int nextNs = sys.StepSupervisor(cur.Ns, eIdx);
                var nextKey = new VerifierKey(cur.Ap, cur.As, cur.Attacked, kv.Value, nextNs);
                if (!parents.ContainsKey(nextKey))
                {
                    parents[nextKey] = new VerifierParent(cur, null);
                    queue.Enqueue(nextKey);
                }
            }

            // 2. Attacked-copy unobservable moves (normal unobs, unobs actuator enablement, sensor erasure, combined)
            foreach (var kv in sys.PlantTransitions[cur.Ap])
            {
                int eIdx = kv.Key;
                int nextAp = kv.Value;
                var ev = sys.Events[eIdx];
                bool enabledBySup = sys.IsEnabledBySupervisor(cur.As, eIdx);

                if (enabledBySup && sys.Unobservable[eIdx])
                {
                    int nextAs = sys.StepSupervisor(cur.As, eIdx);
                    var step = new CyberAttackStep(ev, null, CyberAttackKind.Normal, sys.PlantStates[nextAp], false);
                    if (ucReach.IsBad[nextAp])
                    {
                        var trace = Reconstruct(cur, step, nextAp, false);
                        return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Verifier, trace, trace[trace.Count - 1].TargetPlantState, parents.Count);
                    }
                    var nextKey = new VerifierKey(nextAp, nextAs, cur.Attacked, cur.Np, cur.Ns);
                    if (!parents.ContainsKey(nextKey))
                    {
                        parents[nextKey] = new VerifierParent(cur, step);
                        queue.Enqueue(nextKey);
                    }
                }
                else if (enabledBySup && !sys.Unobservable[eIdx] && erasable[eIdx])
                {
                    var step = new CyberAttackStep(ev, null, CyberAttackKind.SensorErasure, sys.PlantStates[nextAp], false);
                    if (ucReach.IsBad[nextAp])
                    {
                        var trace = Reconstruct(cur, step, nextAp, false);
                        return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Verifier, trace, trace[trace.Count - 1].TargetPlantState, parents.Count);
                    }
                    var nextKey = new VerifierKey(nextAp, cur.As, true, cur.Np, cur.Ns);
                    if (!parents.ContainsKey(nextKey))
                    {
                        parents[nextKey] = new VerifierParent(cur, step);
                        queue.Enqueue(nextKey);
                    }
                }
                else if (!enabledBySup && ev.IsControllable && vulnAct[eIdx])
                {
                    if (sys.Unobservable[eIdx] || erasable[eIdx])
                    {
                        var kind = sys.Unobservable[eIdx] ? CyberAttackKind.ActuatorEnablement : CyberAttackKind.ActuatorEnablement;
                        var step = new CyberAttackStep(ev, null, kind, sys.PlantStates[nextAp], false);
                        if (ucReach.IsBad[nextAp])
                        {
                            var trace = Reconstruct(cur, step, nextAp, false);
                            return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Verifier, trace, trace[trace.Count - 1].TargetPlantState, parents.Count);
                        }
                        var nextKey = new VerifierKey(nextAp, cur.As, true, cur.Np, cur.Ns);
                        if (!parents.ContainsKey(nextKey))
                        {
                            parents[nextKey] = new VerifierParent(cur, step);
                            queue.Enqueue(nextKey);
                        }
                    }
                }
            }

            // 3. Attacked-copy observable moves (normal, actuator enablement of observable event, sensor insertion)
            var obsCandidates = new List<(int oIdx, int nextAp, int nextAs, bool nextAttacked, CyberAttackKind kind, AbstractEvent plantEv, bool immediateSupDetect)>();

            foreach (var kv in sys.PlantTransitions[cur.Ap])
            {
                int eIdx = kv.Key;
                if (sys.Unobservable[eIdx]) continue;
                int nextAp = kv.Value;
                var ev = sys.Events[eIdx];
                bool enabledBySup = sys.IsEnabledBySupervisor(cur.As, eIdx);

                if (enabledBySup)
                {
                    bool supDefined = !sys.SupervisorAlphabet[eIdx] || sys.SupTransitions[cur.As].ContainsKey(eIdx);
                    int nextAs = supDefined ? sys.StepSupervisor(cur.As, eIdx) : cur.As;
                    obsCandidates.Add((eIdx, nextAp, nextAs, cur.Attacked, CyberAttackKind.Normal, ev, !supDefined));
                }
                else if (ev.IsControllable && vulnAct[eIdx])
                {
                    // Observable actuator enablement triggers immediate detection by S
                    obsCandidates.Add((eIdx, nextAp, cur.As, true, CyberAttackKind.ActuatorEnablement, ev, true));
                }
            }

            for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            {
                if (!insertable[eIdx] || sys.Unobservable[eIdx]) continue;
                bool supDefined = !sys.SupervisorAlphabet[eIdx] || sys.SupTransitions[cur.As].ContainsKey(eIdx);
                int nextAs = supDefined ? sys.StepSupervisor(cur.As, eIdx) : cur.As;
                obsCandidates.Add((eIdx, cur.Ap, nextAs, true, CyberAttackKind.SensorInsertion, null, !supDefined));
            }

            foreach (var cand in obsCandidates)
            {
                var oEv = sys.Events[cand.oIdx];
                // Check if this 1-step observable move enters uncontrollable backward reach of unsafe states
                if (ucReach.IsBad[cand.nextAp])
                {
                    bool nomCanMatch = !cand.immediateSupDetect
                        && sys.PlantTransitions[cur.Np].ContainsKey(cand.oIdx)
                        && sys.IsEnabledBySupervisor(cur.Ns, cand.oIdx)
                        && (!sys.SupervisorAlphabet[cand.oIdx] || sys.SupTransitions[cur.Ns].ContainsKey(cand.oIdx));
                    var step = new CyberAttackStep(cand.plantEv, oEv, cand.kind, sys.PlantStates[cand.nextAp], !nomCanMatch);
                    var trace = Reconstruct(cur, step, cand.nextAp, !nomCanMatch);
                    return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Verifier, trace, trace[trace.Count - 1].TargetPlantState, parents.Count);
                }

                if (cand.immediateSupDetect) continue;

                // Synchronize with nominal copy on the same observable event
                if (sys.PlantTransitions[cur.Np].TryGetValue(cand.oIdx, out int nextNp)
                    && sys.IsEnabledBySupervisor(cur.Ns, cand.oIdx)
                    && (!sys.SupervisorAlphabet[cand.oIdx] || sys.SupTransitions[cur.Ns].ContainsKey(cand.oIdx)))
                {
                    int nextNs = sys.StepSupervisor(cur.Ns, cand.oIdx);
                    var nextKey = new VerifierKey(cand.nextAp, cand.nextAs, cand.nextAttacked, nextNp, nextNs);
                    if (!parents.ContainsKey(nextKey))
                    {
                        var step = new CyberAttackStep(cand.plantEv, oEv, cand.kind, sys.PlantStates[cand.nextAp], false);
                        parents[nextKey] = new VerifierParent(cur, step);
                        queue.Enqueue(nextKey);
                    }
                }
            }
        }

        return new GfSafeControllabilityResult(true, GfSafeVerificationMethod.Verifier, Array.Empty<CyberAttackStep>(), null, parents.Count);
    }

    private readonly struct DiagTuple : IEquatable<DiagTuple>, IComparable<DiagTuple>
    {
        public readonly int Ap;
        public readonly int As;
        public readonly bool Attacked;

        public DiagTuple(int ap, int @as, bool attacked)
        {
            Ap = ap;
            As = @as;
            Attacked = attacked;
        }

        public bool Equals(DiagTuple other) => Ap == other.Ap && As == other.As && Attacked == other.Attacked;
        public override bool Equals(object obj) => obj is DiagTuple other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Ap, As, Attacked);
        public int CompareTo(DiagTuple other)
        {
            int c = Ap.CompareTo(other.Ap);
            if (c != 0) return c;
            c = As.CompareTo(other.As);
            if (c != 0) return c;
            return Attacked.CompareTo(other.Attacked);
        }
    }

    private sealed class DiagStateSet : IEquatable<DiagStateSet>
    {
        public readonly DiagTuple[] Items;
        private readonly int _hash;

        public DiagStateSet(IEnumerable<DiagTuple> items)
        {
            var arr = items.Distinct().ToArray();
            Array.Sort(arr);
            Items = arr;
            int h = 17;
            for (int i = 0; i < arr.Length; i++)
                h = unchecked(h * 31 + arr[i].GetHashCode());
            _hash = h;
        }

        public bool IsCertain => Items.Length > 0 && Items.All(t => t.Attacked);

        public bool Equals(DiagStateSet other)
        {
            if (other == null || other._hash != _hash || other.Items.Length != Items.Length) return false;
            for (int i = 0; i < Items.Length; i++)
                if (!Items[i].Equals(other.Items[i])) return false;
            return true;
        }

        public override bool Equals(object obj) => obj is DiagStateSet other && Equals(other);
        public override int GetHashCode() => _hash;
    }

    private static GfSafeControllabilityResult VerifyGfSafeByDiagnoser(
        CyberAttackInternalHelpers.IndexedSystem sys,
        bool[] vulnAct,
        bool[] erasable,
        bool[] insertable,
        CyberAttackInternalHelpers.UncontrollableReach ucReach)
    {
        // Unobservable closure of a set of (ap, as, attacked) tuples, recording a witness step per reached tuple.
        Dictionary<DiagTuple, List<CyberAttackStep>> ExpandUnobservable(
            IEnumerable<(DiagTuple tuple, List<CyberAttackStep> path)> seeds)
        {
            var reached = new Dictionary<DiagTuple, List<CyberAttackStep>>();
            var q = new Queue<DiagTuple>();
            foreach (var (t, path) in seeds)
            {
                if (!reached.ContainsKey(t))
                {
                    reached[t] = path;
                    q.Enqueue(t);
                }
            }

            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                var curPath = reached[cur];
                foreach (var kv in sys.PlantTransitions[cur.Ap])
                {
                    int eIdx = kv.Key;
                    int nextAp = kv.Value;
                    var ev = sys.Events[eIdx];
                    bool enabledBySup = sys.IsEnabledBySupervisor(cur.As, eIdx);

                    if (enabledBySup && sys.Unobservable[eIdx])
                    {
                        var nextT = new DiagTuple(nextAp, sys.StepSupervisor(cur.As, eIdx), cur.Attacked);
                        if (!reached.ContainsKey(nextT))
                        {
                            var nextPath = new List<CyberAttackStep>(curPath)
                            {
                                new CyberAttackStep(ev, null, CyberAttackKind.Normal, sys.PlantStates[nextAp], false)
                            };
                            reached[nextT] = nextPath;
                            q.Enqueue(nextT);
                        }
                    }
                    else if (enabledBySup && !sys.Unobservable[eIdx] && erasable[eIdx])
                    {
                        var nextT = new DiagTuple(nextAp, cur.As, true);
                        if (!reached.ContainsKey(nextT))
                        {
                            var nextPath = new List<CyberAttackStep>(curPath)
                            {
                                new CyberAttackStep(ev, null, CyberAttackKind.SensorErasure, sys.PlantStates[nextAp], false)
                            };
                            reached[nextT] = nextPath;
                            q.Enqueue(nextT);
                        }
                    }
                    else if (!enabledBySup && ev.IsControllable && vulnAct[eIdx] && (sys.Unobservable[eIdx] || erasable[eIdx]))
                    {
                        var nextT = new DiagTuple(nextAp, cur.As, true);
                        if (!reached.ContainsKey(nextT))
                        {
                            var nextPath = new List<CyberAttackStep>(curPath)
                            {
                                new CyberAttackStep(ev, null, CyberAttackKind.ActuatorEnablement, sys.PlantStates[nextAp], false)
                            };
                            reached[nextT] = nextPath;
                            q.Enqueue(nextT);
                        }
                    }
                }
            }

            return reached;
        }

        var initExpanded = ExpandUnobservable(new[] { (new DiagTuple(0, 0, false), new List<CyberAttackStep>()) });
        var initSet = new DiagStateSet(initExpanded.Keys);

        var visited = new HashSet<DiagStateSet> { initSet };
        var queue = new Queue<(DiagStateSet set, Dictionary<DiagTuple, List<CyberAttackStep>> paths)>();
        queue.Enqueue((initSet, initExpanded));

        while (queue.Count > 0)
        {
            var (curSet, curPaths) = queue.Dequeue();
            bool isCertain = curSet.IsCertain;

            // Check if any tuple in this diagnoser state is in the uncontrollable backward reach of unsafe states
            foreach (var t in curSet.Items)
            {
                if (ucReach.IsBad[t.Ap])
                {
                    var trace = new List<CyberAttackStep>(curPaths[t]);
                    trace.AddRange(CyberAttackInternalHelpers.BuildUncontrollableSuffix(sys, ucReach, t.Ap, isCertain));
                    var reached = trace.Count > 0 ? trace[trace.Count - 1].TargetPlantState : sys.PlantStates[t.Ap];
                    return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Diagnoser, trace, reached, visited.Count);
                }
            }

            // Once certain (attack detected), defense disables all controllable events; safe since none is in ucReach.
            if (isCertain) continue;

            // Expand observable transitions
            for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            {
                if (sys.Unobservable[eIdx]) continue;
                var ev = sys.Events[eIdx];
                var nextSeeds = new List<(DiagTuple tuple, List<CyberAttackStep> path)>();

                foreach (var t in curSet.Items)
                {
                    // Plant occurrence of eIdx
                    if (sys.PlantTransitions[t.Ap].TryGetValue(eIdx, out int nextAp))
                    {
                        bool enabledBySup = sys.IsEnabledBySupervisor(t.As, eIdx);
                        if (enabledBySup)
                        {
                            bool supDefined = !sys.SupervisorAlphabet[eIdx] || sys.SupTransitions[t.As].ContainsKey(eIdx);
                            if (!supDefined)
                            {
                                // Immediately detected
                                if (ucReach.IsBad[nextAp])
                                {
                                    var trace = new List<CyberAttackStep>(curPaths[t])
                                    {
                                        new CyberAttackStep(ev, ev, CyberAttackKind.Normal, sys.PlantStates[nextAp], true)
                                    };
                                    trace.AddRange(CyberAttackInternalHelpers.BuildUncontrollableSuffix(sys, ucReach, nextAp, true));
                                    return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Diagnoser, trace, trace[trace.Count - 1].TargetPlantState, visited.Count);
                                }
                            }
                            else
                            {
                                var nextPath = new List<CyberAttackStep>(curPaths[t])
                                {
                                    new CyberAttackStep(ev, ev, CyberAttackKind.Normal, sys.PlantStates[nextAp], false)
                                };
                                nextSeeds.Add((new DiagTuple(nextAp, sys.StepSupervisor(t.As, eIdx), t.Attacked), nextPath));
                            }
                        }
                        else if (ev.IsControllable && vulnAct[eIdx])
                        {
                            // Immediately detected actuator enablement
                            if (ucReach.IsBad[nextAp])
                            {
                                var trace = new List<CyberAttackStep>(curPaths[t])
                                {
                                    new CyberAttackStep(ev, ev, CyberAttackKind.ActuatorEnablement, sys.PlantStates[nextAp], true)
                                };
                                trace.AddRange(CyberAttackInternalHelpers.BuildUncontrollableSuffix(sys, ucReach, nextAp, true));
                                return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Diagnoser, trace, trace[trace.Count - 1].TargetPlantState, visited.Count);
                            }
                        }
                    }

                    // Sensor insertion of eIdx
                    if (insertable[eIdx])
                    {
                        bool supDefined = !sys.SupervisorAlphabet[eIdx] || sys.SupTransitions[t.As].ContainsKey(eIdx);
                        if (!supDefined)
                        {
                            if (ucReach.IsBad[t.Ap])
                            {
                                var trace = new List<CyberAttackStep>(curPaths[t])
                                {
                                    new CyberAttackStep(null, ev, CyberAttackKind.SensorInsertion, sys.PlantStates[t.Ap], true)
                                };
                                trace.AddRange(CyberAttackInternalHelpers.BuildUncontrollableSuffix(sys, ucReach, t.Ap, true));
                                return new GfSafeControllabilityResult(false, GfSafeVerificationMethod.Diagnoser, trace, trace[trace.Count - 1].TargetPlantState, visited.Count);
                            }
                        }
                        else
                        {
                            var nextPath = new List<CyberAttackStep>(curPaths[t])
                            {
                                new CyberAttackStep(null, ev, CyberAttackKind.SensorInsertion, sys.PlantStates[t.Ap], false)
                            };
                            nextSeeds.Add((new DiagTuple(t.Ap, sys.StepSupervisor(t.As, eIdx), true), nextPath));
                        }
                    }
                }

                if (nextSeeds.Count == 0) continue;

                var expanded = ExpandUnobservable(nextSeeds);
                var nextSet = new DiagStateSet(expanded.Keys);
                if (visited.Add(nextSet))
                    queue.Enqueue((nextSet, expanded));
            }
        }

        return new GfSafeControllabilityResult(true, GfSafeVerificationMethod.Diagnoser, Array.Empty<CyberAttackStep>(), null, visited.Count);
    }
}

internal static class CyberAttackInternalHelpers
{
    public static IReadOnlyCollection<AbstractEvent> ToReadOnlyEventSet(IEnumerable<AbstractEvent> events, string paramName)
    {
        if (events == null) return Array.Empty<AbstractEvent>();
        var list = new List<AbstractEvent>();
        var seen = new HashSet<AbstractEvent>();
        foreach (var ev in events)
        {
            if (ev == null || ev is Epsilon)
                throw new ArgumentException("Event collections must not contain null or epsilon.", paramName);
            if (seen.Add(ev)) list.Add(ev);
        }
        return list.AsReadOnly();
    }

    public static IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>> ToReadOnlyReplacementMap(
        IDictionary<AbstractEvent, IEnumerable<AbstractEvent>> map,
        string paramName)
    {
        var dict = new Dictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>>();
        if (map != null)
        {
            foreach (var kv in map)
            {
                if (kv.Key == null || kv.Key is Epsilon)
                    throw new ArgumentException("Replacement source events must not be null or epsilon.", paramName);
                dict[kv.Key] = ToReadOnlyEventSet(kv.Value, paramName);
            }
        }
        return new ReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>>(dict);
    }

    public sealed class IndexedSystem
    {
        public AbstractState[] PlantStates;
        public Dictionary<AbstractState, int> PlantIndex;
        public Dictionary<int, int>[] PlantTransitions;
        public bool[] UnsafePlantStates;

        public AbstractState[] SupStates;
        public Dictionary<AbstractState, int> SupIndex;
        public Dictionary<int, int>[] SupTransitions;
        public bool[] SupervisorAlphabet;

        public AbstractEvent[] Events;
        public Dictionary<AbstractEvent, int> EventIndex;
        public bool[] Unobservable;

        public int PlantCount => PlantStates.Length;
        public int SupCount => SupStates.Length;
        public int EventCount => Events.Length;

        public bool IsEnabledBySupervisor(int sIdx, int eIdx)
        {
            if (!Events[eIdx].IsControllable) return true;
            if (!SupervisorAlphabet[eIdx]) return true;
            return SupTransitions[sIdx].ContainsKey(eIdx);
        }

        public int StepSupervisor(int sIdx, int eIdx)
        {
            if (!SupervisorAlphabet[eIdx]) return sIdx;
            return SupTransitions[sIdx].TryGetValue(eIdx, out int next) ? next : sIdx;
        }
    }

    public sealed class NominalObserverData
    {
        public DFA NominalClosedLoop;
        public DFA ObserverAutomaton;
        public Dictionary<int, int>[] Transitions;
    }

    public sealed class UncontrollableReach
    {
        public bool[] IsBad;
        public int[] NextEvent;
        public int[] NextState;
    }

    public static IndexedSystem IndexSystem(
        DFA plant,
        DFA supervisor,
        IEnumerable<AbstractState> unsafeStates,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> extraEvents)
    {
        if (plant.InitialState == null)
            throw new ArgumentException("Plant automaton must not be empty.", nameof(plant));

        var pStates = new List<AbstractState> { plant.InitialState };
        var pIndex = new Dictionary<AbstractState, int> { [plant.InitialState] = 0 };
        foreach (var s in plant.States)
        {
            if (!pIndex.ContainsKey(s))
            {
                pIndex[s] = pStates.Count;
                pStates.Add(s);
            }
        }

        var sStates = new List<AbstractState>();
        var sIndex = new Dictionary<AbstractState, int>();
        var supAlphabetSet = new HashSet<AbstractEvent>();

        if (supervisor != null)
        {
            if (supervisor.InitialState == null)
                throw new ArgumentException("Supervisor automaton must not be empty.", nameof(supervisor));
            sStates.Add(supervisor.InitialState);
            sIndex[supervisor.InitialState] = 0;
            foreach (var s in supervisor.States)
            {
                if (!sIndex.ContainsKey(s))
                {
                    sIndex[s] = sStates.Count;
                    sStates.Add(s);
                }
            }
            foreach (var e in supervisor.Events)
                supAlphabetSet.Add(e);
        }
        else
        {
            var dummy = new State("S0", Marking.Marked);
            sStates.Add(dummy);
            sIndex[dummy] = 0;
        }

        var events = new List<AbstractEvent>();
        var eIndex = new Dictionary<AbstractEvent, int>();
        void AddEvent(AbstractEvent e)
        {
            if (e != null && !(e is Epsilon) && !eIndex.ContainsKey(e))
            {
                eIndex[e] = events.Count;
                events.Add(e);
            }
        }

        foreach (var e in plant.Events) AddEvent(e);
        if (supervisor != null)
            foreach (var e in supervisor.Events) AddEvent(e);
        if (unobservableEvents != null)
            foreach (var e in unobservableEvents) AddEvent(e);
        if (extraEvents != null)
            foreach (var e in extraEvents) AddEvent(e);

        var pTrans = new Dictionary<int, int>[pStates.Count];
        for (int i = 0; i < pTrans.Length; i++) pTrans[i] = new Dictionary<int, int>();
        foreach (var t in plant.Transitions)
            pTrans[pIndex[t.Origin]][eIndex[t.Trigger]] = pIndex[t.Destination];

        var sTrans = new Dictionary<int, int>[sStates.Count];
        for (int i = 0; i < sTrans.Length; i++) sTrans[i] = new Dictionary<int, int>();
        if (supervisor != null)
        {
            foreach (var t in supervisor.Transitions)
                sTrans[sIndex[t.Origin]][eIndex[t.Trigger]] = sIndex[t.Destination];
        }

        var unsafeMask = new bool[pStates.Count];
        foreach (var u in unsafeStates)
        {
            if (u == null) throw new ArgumentException("Unsafe states must not contain null.", nameof(unsafeStates));
            if (pIndex.TryGetValue(u, out int idx))
                unsafeMask[idx] = true;
        }

        var unobsSet = new HashSet<AbstractEvent>(unobservableEvents ?? Array.Empty<AbstractEvent>());
        var unobsMask = new bool[events.Count];
        var supAlphaMask = new bool[events.Count];
        for (int i = 0; i < events.Count; i++)
        {
            unobsMask[i] = unobsSet.Contains(events[i]);
            supAlphaMask[i] = supAlphabetSet.Contains(events[i]);
        }

        return new IndexedSystem
        {
            PlantStates = pStates.ToArray(),
            PlantIndex = pIndex,
            PlantTransitions = pTrans,
            UnsafePlantStates = unsafeMask,
            SupStates = sStates.ToArray(),
            SupIndex = sIndex,
            SupTransitions = sTrans,
            SupervisorAlphabet = supAlphaMask,
            Events = events.ToArray(),
            EventIndex = eIndex,
            Unobservable = unobsMask
        };
    }

    public static bool[] BuildEventMask(IndexedSystem sys, IEnumerable<AbstractEvent> subset)
    {
        var mask = new bool[sys.EventCount];
        if (subset == null) return mask;
        foreach (var e in subset)
        {
            if (sys.EventIndex.TryGetValue(e, out int idx))
                mask[idx] = true;
        }
        return mask;
    }

    public static NominalObserverData BuildNominalObserver(IndexedSystem sys)
    {
        // Build reachable nominal closed loop S / G
        var nomIndex = new Dictionary<(int p, int s), int>();
        var nomPairs = new List<(int p, int s)>();
        var nomTrans = new List<Dictionary<int, int>>();
        var q = new Queue<int>();

        int GetOrAddNom(int p, int s)
        {
            if (!nomIndex.TryGetValue((p, s), out int id))
            {
                id = nomPairs.Count;
                nomIndex[(p, s)] = id;
                nomPairs.Add((p, s));
                nomTrans.Add(new Dictionary<int, int>());
                q.Enqueue(id);
            }
            return id;
        }

        GetOrAddNom(0, 0);
        while (q.Count > 0)
        {
            int id = q.Dequeue();
            var (p, s) = nomPairs[id];
            foreach (var kv in sys.PlantTransitions[p])
            {
                int eIdx = kv.Key;
                if (!sys.IsEnabledBySupervisor(s, eIdx)) continue;
                if (sys.SupervisorAlphabet[eIdx] && !sys.SupTransitions[s].ContainsKey(eIdx) && !sys.Unobservable[eIdx])
                    continue;
                int nextS = sys.StepSupervisor(s, eIdx);
                int nextId = GetOrAddNom(kv.Value, nextS);
                nomTrans[id][eIdx] = nextId;
            }
        }

        // Build NominalClosedLoop DFA
        var nomDfaStates = new State[nomPairs.Count];
        for (int i = 0; i < nomPairs.Count; i++)
        {
            var (p, s) = nomPairs[i];
            var marking = (sys.PlantStates[p].IsMarked && sys.SupStates[s].IsMarked) ? Marking.Marked : Marking.Unmarked;
            nomDfaStates[i] = new State($"({sys.PlantStates[p]},{sys.SupStates[s]})", marking);
        }
        var nomDfaTrans = new List<Transition>();
        for (int i = 0; i < nomTrans.Count; i++)
            foreach (var kv in nomTrans[i])
                nomDfaTrans.Add(new Transition(nomDfaStates[i], sys.Events[kv.Key], nomDfaStates[kv.Value]));
        var nomDfa = new DFA(nomDfaTrans, nomDfaStates[0], "NominalClosedLoop", sys.Events);

        // Subset construction for Obs(S / G)
        StateBitSet CloseUnobs(IEnumerable<int> seeds)
        {
            var visited = new HashSet<int>();
            var bq = new Queue<int>();
            foreach (var id in seeds)
                if (visited.Add(id)) bq.Enqueue(id);
            while (bq.Count > 0)
            {
                int u = bq.Dequeue();
                foreach (var kv in nomTrans[u])
                {
                    if (sys.Unobservable[kv.Key] && visited.Add(kv.Value))
                        bq.Enqueue(kv.Value);
                }
            }
            return new StateBitSet(visited);
        }

        var obsIndex = new Dictionary<StateBitSet, int>();
        var obsSets = new List<StateBitSet>();
        var obsTrans = new List<Dictionary<int, int>>();
        var oq = new Queue<int>();

        int GetOrAddObs(StateBitSet set)
        {
            if (!obsIndex.TryGetValue(set, out int id))
            {
                id = obsSets.Count;
                obsIndex[set] = id;
                obsSets.Add(set);
                obsTrans.Add(new Dictionary<int, int>());
                oq.Enqueue(id);
            }
            return id;
        }

        GetOrAddObs(CloseUnobs(new[] { 0 }));
        while (oq.Count > 0)
        {
            int id = oq.Dequeue();
            var set = obsSets[id];
            for (int eIdx = 0; eIdx < sys.EventCount; eIdx++)
            {
                if (sys.Unobservable[eIdx]) continue;
                List<int> nextSeeds = null;
                foreach (int u in set.Elements)
                {
                    if (nomTrans[u].TryGetValue(eIdx, out int v))
                    {
                        nextSeeds ??= new List<int>();
                        nextSeeds.Add(v);
                    }
                }
                if (nextSeeds != null)
                {
                    int nextObsId = GetOrAddObs(CloseUnobs(nextSeeds));
                    obsTrans[id][eIdx] = nextObsId;
                }
            }
        }

        var obsDfaStates = new State[obsSets.Count];
        for (int i = 0; i < obsSets.Count; i++)
        {
            bool marked = obsSets[i].Elements.Any(id => nomDfaStates[id].IsMarked);
            obsDfaStates[i] = new State($"O{i}", marked ? Marking.Marked : Marking.Unmarked);
        }
        var obsDfaTrans = new List<Transition>();
        for (int i = 0; i < obsTrans.Count; i++)
            foreach (var kv in obsTrans[i])
                obsDfaTrans.Add(new Transition(obsDfaStates[i], sys.Events[kv.Key], obsDfaStates[kv.Value]));
        var obsEvents = sys.Events.Where((_, idx) => !sys.Unobservable[idx]).ToArray();
        var obsDfa = new DFA(obsDfaTrans, obsDfaStates[0], "NominalObserver", obsEvents);

        return new NominalObserverData
        {
            NominalClosedLoop = nomDfa,
            ObserverAutomaton = obsDfa,
            Transitions = obsTrans.ToArray()
        };
    }

    public static UncontrollableReach ComputeUncontrollableBackwardReach(IndexedSystem sys)
    {
        int n = sys.PlantCount;
        var rev = new List<(int from, int eIdx)>[n];
        for (int i = 0; i < n; i++) rev[i] = new List<(int, int)>();

        for (int p = 0; p < n; p++)
        {
            foreach (var kv in sys.PlantTransitions[p])
            {
                if (!sys.Events[kv.Key].IsControllable)
                    rev[kv.Value].Add((p, kv.Key));
            }
        }

        var isBad = new bool[n];
        var nextEvent = new int[n];
        var nextState = new int[n];
        for (int i = 0; i < n; i++)
        {
            nextEvent[i] = -1;
            nextState[i] = -1;
        }

        var q = new Queue<int>();
        for (int p = 0; p < n; p++)
        {
            if (sys.UnsafePlantStates[p])
            {
                isBad[p] = true;
                q.Enqueue(p);
            }
        }

        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            foreach (var (prev, eIdx) in rev[cur])
            {
                if (!isBad[prev])
                {
                    isBad[prev] = true;
                    nextEvent[prev] = eIdx;
                    nextState[prev] = cur;
                    q.Enqueue(prev);
                }
            }
        }

        return new UncontrollableReach
        {
            IsBad = isBad,
            NextEvent = nextEvent,
            NextState = nextState
        };
    }

    public static List<CyberAttackStep> BuildUncontrollableSuffix(
        IndexedSystem sys,
        UncontrollableReach ucReach,
        int startPlantState,
        bool detected)
    {
        var suffix = new List<CyberAttackStep>();
        int cur = startPlantState;
        while (!sys.UnsafePlantStates[cur] && ucReach.NextState[cur] >= 0)
        {
            int eIdx = ucReach.NextEvent[cur];
            int next = ucReach.NextState[cur];
            var ev = sys.Events[eIdx];
            var obsEv = sys.Unobservable[eIdx] ? null : ev;
            suffix.Add(new CyberAttackStep(ev, obsEv, CyberAttackKind.Normal, sys.PlantStates[next], detected));
            cur = next;
        }
        return suffix;
    }

    public sealed class StateBitSet : IEquatable<StateBitSet>
    {
        public readonly int[] Elements;
        private readonly int _hash;

        public StateBitSet(IEnumerable<int> elements)
        {
            var arr = elements.Distinct().ToArray();
            Array.Sort(arr);
            Elements = arr;
            int h = 17;
            for (int i = 0; i < arr.Length; i++)
                h = unchecked(h * 31 + arr[i]);
            _hash = h;
        }

        public bool Equals(StateBitSet other)
        {
            if (other == null || other._hash != _hash || other.Elements.Length != Elements.Length) return false;
            for (int i = 0; i < Elements.Length; i++)
                if (Elements[i] != other.Elements[i]) return false;
            return true;
        }

        public override bool Equals(object obj) => obj is StateBitSet other && Equals(other);
        public override int GetHashCode() => _hash;
    }
}
