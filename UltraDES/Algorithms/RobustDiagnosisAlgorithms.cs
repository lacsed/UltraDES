#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using IndexedPlant = UltraDES.RepeatedFaultDiagnosisAlgorithms.IndexedPlant;
using SensorState = (int State, UltraDES.IntermittentSensorStatus Status);

namespace UltraDES;

/// <summary>Label of a sensor in Fig. 2 of Carvalho, Moreira and Basilio, Automatica 79 (2017), 315–325.</summary>
public enum IntermittentSensorStatus
{
    /// <summary>The sensor has never missed its event.</summary>
    N,

    /// <summary>The sensor has missed its event and has not reported it since the last miss.</summary>
    F,

    /// <summary>The sensor has reported its event since the last miss.</summary>
    R
}

/// <summary>Online N/F/R observers, one per sensor, sharing the same dilated observation alphabet.</summary>
/// <remarks>Each observer estimates pairs of plant states and labels as in Eqs. (2)–(3) of
/// L. K. Carvalho, M. V. Moreira and J. C. Basilio, “Diagnosability of intermittent sensor faults in
/// discrete event systems,” Automatica 79:315–325, 2017, doi:10.1016/j.automatica.2017.01.017.</remarks>
public sealed class IntermittentSensorFaultStatusDiagnoser
{
    private readonly Dictionary<AbstractEvent, ProjectedObserver<SensorState>> _observers;

    internal IntermittentSensorFaultStatusDiagnoser(Dictionary<AbstractEvent, ProjectedObserver<SensorState>> observers)
        => _observers = observers;

    /// <summary>Returns the possible current labels of each sensor after an observation, including hidden continuations.</summary>
    /// <param name="observedTrace">Reported events only, in observation order.</param>
    /// <returns>Per-sensor sets of labels, or null for an impossible observation. A singleton means certainty.
    /// These are marginal estimates, not a claim that all combinations are jointly possible.</returns>
    /// <exception cref="ArgumentNullException">The trace is null.</exception>
    /// <exception cref="ArgumentException">The trace contains a null event.</exception>
    public IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<IntermittentSensorStatus>>? Diagnose(
        IEnumerable<AbstractEvent> observedTrace)
    {
        if (observedTrace == null) throw new ArgumentNullException(nameof(observedTrace));
        var trace = observedTrace.ToArray();
        var result = new Dictionary<AbstractEvent, IReadOnlyCollection<IntermittentSensorStatus>>();
        foreach (var pair in _observers)
        {
            var observer = pair.Value;
            var current = 0;
            foreach (var ev in trace)
            {
                if (ev == null) throw new ArgumentException("Observation trace must not contain null events.", nameof(observedTrace));
                if (!observer.Next[current].TryGetValue(ev, out current)) return null;
            }
            result.Add(pair.Key, Array.AsReadOnly(observer.Estimates[current].Select(s => s.Status).Distinct().OrderBy(s => s).ToArray()));
        }
        return new ReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<IntermittentSensorStatus>>(result);
    }
}

/// <summary>Represents the online diagnosis verdict of a single partial diagnoser.</summary>
public enum FaultDiagnosisStatus
{
    /// <summary>No fault has occurred in any consistent plant trajectory.</summary>
    NormalCertain,

    /// <summary>A fault is guaranteed to have occurred in every consistent plant trajectory.</summary>
    FaultCertain,

    /// <summary>Both normal and faulty plant trajectories are consistent with the observation.</summary>
    Uncertain,

    /// <summary>The observed event sequence is not possible under this sensor-failure mode.</summary>
    Inconsistent
}

/// <summary>Holds the dilated automaton and shadow-event mappings produced by language dilation.</summary>
/// <remarks>
/// Implements the language dilation operator of L. K. Carvalho, J. C. Basilio, and M. V. Moreira,
/// "Robust diagnosis of discrete event systems against intermittent loss of observations,"
/// Automatica, 48(9):2068–2078, 2012, doi:10.1016/j.automatica.2012.06.042.
/// </remarks>
public sealed class IntermittentLossDilationResult
{
    internal IntermittentLossDilationResult(
        DFA dilatedAutomaton,
        Dictionary<AbstractEvent, AbstractEvent> shadowEventMap,
        Dictionary<AbstractEvent, AbstractEvent> reverseShadowEventMap)
    {
        DilatedAutomaton = dilatedAutomaton;
        ShadowEventMap = new ReadOnlyDictionary<AbstractEvent, AbstractEvent>(shadowEventMap);
        ReverseShadowEventMap = new ReadOnlyDictionary<AbstractEvent, AbstractEvent>(reverseShadowEventMap);
        ShadowEvents = Array.AsReadOnly(shadowEventMap.Values.ToArray());
    }

    /// <summary>Gets the dilated deterministic automaton containing both original and unobservable shadow transitions.</summary>
    public DFA DilatedAutomaton { get; }

    /// <summary>Gets the mapping from each susceptible observable event to its fresh unobservable shadow event.</summary>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent> ShadowEventMap { get; }

    /// <summary>Gets the reverse mapping from each shadow event back to its original plant event.</summary>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent> ReverseShadowEventMap { get; }

    /// <summary>Gets the collection of all unobservable shadow events added during dilation.</summary>
    public IReadOnlyCollection<AbstractEvent> ShadowEvents { get; }
}

/// <summary>Holds the outcome of a robust diagnosability or intermittent sensor fault diagnosability check.</summary>
/// <remarks>Intermittent-loss and sensor-fault witnesses are runs of <see cref="DilatedAutomaton"/>.
/// Use <see cref="ReverseShadowEventMap"/> to replace missed reports such as <c>e_lost</c> with plant events.
/// For all-subsets permanent loss both conflicting modes report the entire vulnerable set, not a specific pair.</remarks>
public sealed class RobustDiagnosisResult
{
    internal RobustDiagnosisResult(IntermittentLossDilationResult dilation, bool isDiagnosable,
        IReadOnlyList<AbstractEvent> prefix, IReadOnlyList<AbstractEvent> cycle, AbstractEvent? conflictingSensor = null)
        : this(isDiagnosable, prefix, cycle, dilation.DilatedAutomaton)
    {
        ReverseShadowEventMap = dilation.ReverseShadowEventMap;
        ConflictingSensorEvent = conflictingSensor;
    }

    /// <summary>Creates a robust diagnosis verification result.</summary>
    /// <param name="isDiagnosable">Whether the tested diagnosability property holds.</param>
    /// <param name="witnessPrefix">The event prefix reaching an indeterminate cycle or deadlock when false, or empty.</param>
    /// <param name="witnessCycle">The indeterminate cycle, or empty for success or a deadlock.</param>
    /// <param name="dilatedAutomaton">The dilated automaton used during verification, if applicable.</param>
    /// <param name="conflictingFaultyMode">The permanent sensor-loss mode on the faulty run when a mode-pair counterexample is found.</param>
    /// <param name="conflictingNormalMode">The permanent sensor-loss mode on the normal run when a mode-pair counterexample is found.</param>
    public RobustDiagnosisResult(
        bool isDiagnosable,
        IReadOnlyList<AbstractEvent> witnessPrefix,
        IReadOnlyList<AbstractEvent> witnessCycle,
        DFA? dilatedAutomaton = null,
        IReadOnlyCollection<AbstractEvent>? conflictingFaultyMode = null,
        IReadOnlyCollection<AbstractEvent>? conflictingNormalMode = null)
    {
        IsDiagnosable = isDiagnosable;
        WitnessPrefix = witnessPrefix ?? Array.Empty<AbstractEvent>();
        WitnessCycle = witnessCycle ?? Array.Empty<AbstractEvent>();
        if (WitnessPrefix.Count == 0 && WitnessCycle.Count == 0)
        {
            WitnessTrace = Array.Empty<AbstractEvent>();
        }
        else
        {
            var combined = new AbstractEvent[WitnessPrefix.Count + WitnessCycle.Count];
            for (var i = 0; i < WitnessPrefix.Count; i++) combined[i] = WitnessPrefix[i];
            for (var i = 0; i < WitnessCycle.Count; i++) combined[WitnessPrefix.Count + i] = WitnessCycle[i];
            WitnessTrace = combined;
        }
        DilatedAutomaton = dilatedAutomaton;
        ConflictingFaultyMode = conflictingFaultyMode;
        ConflictingNormalMode = conflictingNormalMode;
    }

    /// <summary>Gets whether the plant satisfies the tested robust or sensor-fault diagnosability property.</summary>
    public bool IsDiagnosable { get; }

    /// <summary>Gets a prefix trace reaching an indeterminate cycle or deadlock when <see cref="IsDiagnosable"/> is false.</summary>
    public IReadOnlyList<AbstractEvent> WitnessPrefix { get; }

    /// <summary>Gets the indeterminate cycle. On failure an empty cycle denotes a deadlock at the end of the prefix;
    /// the internal silent completion loop is omitted.</summary>
    public IReadOnlyList<AbstractEvent> WitnessCycle { get; }

    /// <summary>Gets the concatenation of <see cref="WitnessPrefix"/> and <see cref="WitnessCycle"/>.</summary>
    public IReadOnlyList<AbstractEvent> WitnessTrace { get; }

    /// <summary>Gets the dilated automaton constructed for intermittent loss or intermittent sensor fault analysis, if applicable.</summary>
    public DFA? DilatedAutomaton { get; }

    /// <summary>Maps each shadow in the dilated alphabet (including in witnesses) to its original plant event.
    /// Null for permanent-loss checks and results constructed without a dilation mapping.</summary>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent>? ReverseShadowEventMap { get; }

    /// <summary>Gets a sensor violating the per-sensor F- or R-diagnosability check, or null if not applicable.</summary>
    public AbstractEvent? ConflictingSensorEvent { get; }

    /// <summary>Gets the permanent sensor-loss mode on the faulty run for a counterexample, if applicable.</summary>
    public IReadOnlyCollection<AbstractEvent>? ConflictingFaultyMode { get; }

    /// <summary>Gets the permanent sensor-loss mode on the confounding normal run for a counterexample, if applicable.</summary>
    public IReadOnlyCollection<AbstractEvent>? ConflictingNormalMode { get; }
}

/// <summary>Represents the fused online diagnosis verdict from a bank of partial diagnosers.</summary>
public sealed class PermanentLossOnlineDiagnosis
{
    /// <summary>Creates an online diagnosis summary from per-mode partial diagnoser verdicts.</summary>
    /// <param name="modeStatuses">One <see cref="FaultDiagnosisStatus"/> per configured sensor-failure mode.</param>
    /// <exception cref="ArgumentNullException"><paramref name="modeStatuses"/> is null.</exception>
    public PermanentLossOnlineDiagnosis(IReadOnlyList<FaultDiagnosisStatus> modeStatuses)
    {
        if (modeStatuses == null) throw new ArgumentNullException(nameof(modeStatuses));
        ModeStatuses = modeStatuses;

        var consistent = new List<int>();
        var allFault = true;
        var allNormal = true;
        for (var i = 0; i < modeStatuses.Count; i++)
        {
            var st = modeStatuses[i];
            if (st == FaultDiagnosisStatus.Inconsistent) continue;
            consistent.Add(i);
            if (st != FaultDiagnosisStatus.FaultCertain) allFault = false;
            if (st != FaultDiagnosisStatus.NormalCertain) allNormal = false;
        }

        ConsistentModeIndices = consistent.ToArray();
        IsInconsistent = consistent.Count == 0;
        IsFaultCertain = consistent.Count > 0 && allFault;
        IsNormalCertain = consistent.Count > 0 && allNormal;
        IsUncertain = consistent.Count > 0 && !allFault && !allNormal;
    }

    /// <summary>Gets whether every consistent sensor-failure mode guarantees that a fault occurred.</summary>
    public bool IsFaultCertain { get; }

    /// <summary>Gets whether every consistent sensor-failure mode guarantees that no fault occurred.</summary>
    public bool IsNormalCertain { get; }

    /// <summary>Gets whether the observation is consistent with at least one mode but does not yet decide fault vs. normal.</summary>
    public bool IsUncertain { get; }

    /// <summary>Gets whether no configured sensor-failure mode can explain the observation sequence.</summary>
    public bool IsInconsistent { get; }

    /// <summary>Gets the indices of all failure modes whose partial diagnoser accepts the observed trace.</summary>
    public IReadOnlyList<int> ConsistentModeIndices { get; }

    /// <summary>Gets the individual status reported by each partial diagnoser in the bank.</summary>
    public IReadOnlyList<FaultDiagnosisStatus> ModeStatuses { get; }
}

/// <summary>
/// An online bank of partial diagnosers for robust fault diagnosis under unknown permanent sensor losses.
/// </summary>
/// <remarks>
/// Implements the online partial-diagnoser architecture of L. K. Carvalho, M. V. Moreira, J. C. Basilio, and S. Lafortune,
/// "Robust diagnosis of discrete-event systems against permanent loss of observations,"
/// Automatica, 49(1):223–231, 2013, doi:10.1016/j.automatica.2012.09.017.
/// </remarks>
public sealed class PermanentLossDiagnoserBank
{
    internal PermanentLossDiagnoserBank(
        IReadOnlyList<IReadOnlyCollection<AbstractEvent>> failureModes,
        IReadOnlyList<RepeatedFaultDiagnoser> partialDiagnosers)
    {
        FailureModes = failureModes;
        PartialDiagnosers = partialDiagnosers;
    }

    /// <summary>Gets the permanent sensor-failure modes (each a set of permanently lost observable events).</summary>
    public IReadOnlyList<IReadOnlyCollection<AbstractEvent>> FailureModes { get; }

    /// <summary>Gets the partial diagnoser built for each corresponding mode in <see cref="FailureModes"/>.</summary>
    public IReadOnlyList<RepeatedFaultDiagnoser> PartialDiagnosers { get; }

    /// <summary>Runs the observed event stream through every partial diagnoser and fuses their verdicts.</summary>
    /// <param name="observedTrace">The online sequence of observed events.</param>
    /// <returns>A <see cref="PermanentLossOnlineDiagnosis"/> summarizing consistent modes and overall certainty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="observedTrace"/> is null.</exception>
    public PermanentLossOnlineDiagnosis Diagnose(IEnumerable<AbstractEvent> observedTrace)
    {
        if (observedTrace == null) throw new ArgumentNullException(nameof(observedTrace));
        var trace = observedTrace.ToArray();
        var statuses = new FaultDiagnosisStatus[PartialDiagnosers.Count];

        for (var i = 0; i < PartialDiagnosers.Count; i++)
        {
            var info = PartialDiagnosers[i].Diagnose(trace);
            if (info == null)
                statuses[i] = FaultDiagnosisStatus.Inconsistent;
            else if (info.IsKappaCertain)
                statuses[i] = FaultDiagnosisStatus.FaultCertain;
            else if (info.IsBelowKappaCertain)
                statuses[i] = FaultDiagnosisStatus.NormalCertain;
            else
                statuses[i] = FaultDiagnosisStatus.Uncertain;
        }

        return new PermanentLossOnlineDiagnosis(statuses);
    }
}

/// <summary>
/// Implements robust fault diagnosis against intermittent and permanent loss of observations,
/// as well as diagnosability of intermittent sensor faults.
/// </summary>
/// <remarks>
/// Verification uses private silent self-loops at deadlocks (Silva and Basilio, IEEE Trans. Cybernetics,
/// 2026, footnote 1, doi:10.1109/TCYB.2026.3756888). Online builders omit these loops. Plant faults
/// are ordinarily unobservable; accepting observable plant faults is an UltraDES extension.
/// References:
/// <list type="bullet">
/// <item><description>
/// L. K. Carvalho, J. C. Basilio, and M. V. Moreira, "Robust diagnosis of discrete event systems against
/// intermittent loss of observations," Automatica, 48(9):2068–2078, 2012, doi:10.1016/j.automatica.2012.06.042.
/// </description></item>
/// <item><description>
/// L. K. Carvalho, M. V. Moreira, J. C. Basilio, and S. Lafortune, "Robust diagnosis of discrete-event systems against
/// permanent loss of observations," Automatica, 49(1):223–231, 2013, doi:10.1016/j.automatica.2012.09.017.
/// </description></item>
/// <item><description>
/// L. K. Carvalho, M. V. Moreira, and J. C. Basilio, "Diagnosability of intermittent sensor faults in discrete event systems,"
/// Automatica, 79:315–325, 2017, doi:10.1016/j.automatica.2017.01.017.
/// </description></item>
/// </list>
/// </remarks>
public static class RobustDiagnosisAlgorithms
{
    /// <summary>
    /// Constructs the dilated automaton adding an unobservable shadow transition for every occurrence
    /// of an event susceptible to intermittent observation loss.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="intermittentLossEvents">Observable events whose occurrences may intermittently go unobserved.</param>
    /// <returns>An <see cref="IntermittentLossDilationResult"/> containing the dilated automaton and shadow event maps.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plant"/> or <paramref name="intermittentLossEvents"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="intermittentLossEvents"/> contains null.</exception>
    public static IntermittentLossDilationResult DilateForIntermittentLoss(
        DFA plant,
        IEnumerable<AbstractEvent> intermittentLossEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var lossSet = RepeatedFaultDiagnosisAlgorithms.ToEventSet(intermittentLossEvents, nameof(intermittentLossEvents));

        var existingNames = new HashSet<string>(plant.Events.Select(e => e.ToString() ?? string.Empty));
        var shadowMap = new Dictionary<AbstractEvent, AbstractEvent>();
        var reverseMap = new Dictionary<AbstractEvent, AbstractEvent>();

        foreach (var ev in lossSet)
        {
            var baseName = ev.ToString() ?? "e";
            var candidate = $"{baseName}_lost";
            var suffix = 1;
            while (existingNames.Contains(candidate))
                candidate = $"{baseName}_lost_{suffix++}";
            existingNames.Add(candidate);

            var shadow = new Event(candidate, ev.Controllability);
            shadowMap[ev] = shadow;
            reverseMap[shadow] = ev;
        }

        if (plant.Size == 0 || plant.InitialState == null)
        {
            var emptyDfa = new DFA(Array.Empty<Transition>(), new State("Empty", Marking.Unmarked), $"Dilated({plant.Name})");
            return new IntermittentLossDilationResult(emptyDfa, shadowMap, reverseMap);
        }

        var transitions = new List<Transition>();
        foreach (var t in plant.Transitions)
        {
            transitions.Add(t);
            if (shadowMap.TryGetValue(t.Trigger, out var shadow))
                transitions.Add(new Transition(t.Origin, shadow, t.Destination));
        }

        var dilated = new DFA(transitions, plant.InitialState, $"Dilated({plant.Name})");
        return new IntermittentLossDilationResult(dilated, shadowMap, reverseMap);
    }

    /// <summary>
    /// Verifies robust diagnosability against intermittent loss of observations using language dilation
    /// and the single-site verifier at kappa = 1.
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="intermittentLossEvents">Observable events susceptible to intermittent loss of observations.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> with the dilated automaton and a witness when false.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">Any event collection contains null.</exception>
    public static RobustDiagnosisResult IsRobustlyDiagnosableAgainstIntermittentLoss(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> intermittentLossEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = RepeatedFaultDiagnosisAlgorithms.ToEventSet(faultEvents, nameof(faultEvents));
        var unobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var dilation = DilateForIntermittentLoss(plant, intermittentLossEvents);

        var dilatedFaults = new HashSet<AbstractEvent>(faults);
        foreach (var f in faults)
        {
            if (dilation.ShadowEventMap.TryGetValue(f, out var shadowFault))
                dilatedFaults.Add(shadowFault);
        }

        var dilatedUnobs = new HashSet<AbstractEvent>(unobs);
        foreach (var s in dilation.ShadowEvents)
            dilatedUnobs.Add(s);

        var res = RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultDiagnosable(dilation.DilatedAutomaton,
            dilatedFaults, dilatedUnobs, 1, RepeatedFaultVerificationMethod.Verifier);
        return new RobustDiagnosisResult(dilation, res.IsDiagnosable, res.WitnessPrefix, res.WitnessCycle);
    }

    /// <summary>
    /// Builds the robust online diagnoser against intermittent loss of observations on the dilated plant model.
    /// The online builder does not complete deadlocks.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="intermittentLossEvents">Observable events susceptible to intermittent loss of observations.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> operating directly on the observable alphabet of <paramref name="plant"/>.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">Any event collection contains null.</exception>
    public static RepeatedFaultDiagnoser BuildRobustIntermittentDiagnoser(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> intermittentLossEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = RepeatedFaultDiagnosisAlgorithms.ToEventSet(faultEvents, nameof(faultEvents));
        var unobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var dilation = DilateForIntermittentLoss(plant, intermittentLossEvents);

        var dilatedFaults = new HashSet<AbstractEvent>(faults);
        foreach (var f in faults)
        {
            if (dilation.ShadowEventMap.TryGetValue(f, out var shadowFault))
                dilatedFaults.Add(shadowFault);
        }

        var dilatedUnobs = new HashSet<AbstractEvent>(unobs);
        foreach (var s in dilation.ShadowEvents)
            dilatedUnobs.Add(s);

        var indexed = RepeatedFaultDiagnosisAlgorithms.IndexedPlant.Build(dilation.DilatedAutomaton);
        var built = RepeatedFaultDiagnosisAlgorithms.BuildDiagnoserInternal(
            indexed, dilatedFaults, dilatedUnobs, 1, $"RobustIntermittentDiagnoser({plant.Name})");
        return built.Diagnoser;
    }

    /// <summary>
    /// Verifies robust diagnosability against permanent loss of any subset of <paramref name="vulnerableSensorEvents"/>
    /// using one single-site verifier at kappa = 1 without enumerating all <c>2^|V|</c> subsets.
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="vulnerableSensorEvents">Observable sensor events that may permanently fail in any combination.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> indicating robust diagnosability across all <c>2^|V|</c> sensor-loss subsets.</returns>
    /// <remarks>
    /// Because all subsets of <paramref name="vulnerableSensorEvents"/> are admissible failure modes, both within-mode
    /// and cross-mode confusion across <c>2^|V|</c> modes reduce exactly to one verifier with
    /// unobservable alphabet <c>unobservableEvents ∪ vulnerableSensorEvents</c>.
    /// This reduction is an UltraDES extension, not a claim of the 2013 paper: erasing all of V preserves
    /// any equality across modes, and losing all of V is itself admissible. On failure both conflicting
    /// modes are V, the worst case, not necessarily the original conflicting pair.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">Any event collection contains null.</exception>
    public static RobustDiagnosisResult IsRobustlyDiagnosableAgainstPermanentLoss(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> vulnerableSensorEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = RepeatedFaultDiagnosisAlgorithms.ToEventSet(faultEvents, nameof(faultEvents));
        var unobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var vuln = RepeatedFaultDiagnosisAlgorithms.ToEventSet(vulnerableSensorEvents, nameof(vulnerableSensorEvents));

        var worstCaseUnobs = new HashSet<AbstractEvent>(unobs);
        foreach (var v in vuln) worstCaseUnobs.Add(v);

        var res = RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultDiagnosable(plant,
            faults, worstCaseUnobs, 1, RepeatedFaultVerificationMethod.Verifier);
        if (res.IsDiagnosable)
            return new RobustDiagnosisResult(true, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var vulnArray = vuln.ToArray();
        return new RobustDiagnosisResult(false, res.WitnessPrefix, res.WitnessCycle, null, vulnArray, vulnArray);
    }

    /// <summary>
    /// Verifies robust diagnosability against permanent loss of observations across an explicit family
    /// of permanent sensor-failure modes, checking both within-mode and cross-mode indistinguishability
    /// using one product of two plant copies per mode pair.
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="sensorFailureModes">
    /// The admissible permanent sensor-loss modes (each element is the set of observable events lost in that mode).
    /// Include an empty set to represent the nominal (no-sensor-loss) mode.
    /// </param>
    /// <returns>
    /// A <see cref="RobustDiagnosisResult"/> reporting the conflicting mode pair and witness trace when false.
    /// </returns>
    /// <exception cref="ArgumentNullException">Any argument or mode collection is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="sensorFailureModes"/> is empty or contains null events.</exception>
    public static RobustDiagnosisResult IsRobustlyDiagnosableAgainstPermanentLoss(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> sensorFailureModes)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (sensorFailureModes == null) throw new ArgumentNullException(nameof(sensorFailureModes));
        if (sensorFailureModes.Count == 0)
            throw new ArgumentException("At least one sensor-failure mode is required.", nameof(sensorFailureModes));

        var faults = RepeatedFaultDiagnosisAlgorithms.ToEventSet(faultEvents, nameof(faultEvents));
        var baseUnobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var modes = new HashSet<AbstractEvent>[sensorFailureModes.Count];
        for (var i = 0; i < sensorFailureModes.Count; i++)
            modes[i] = RepeatedFaultDiagnosisAlgorithms.ToEventSet(sensorFailureModes[i], nameof(sensorFailureModes));

        if (plant.Size == 0)
            return new RobustDiagnosisResult(true, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var indexed = IndexedPlant.BuildForVerification(plant, faults);

        // Check every pair (M_faulty, M_normal): if M_faulty == M_normal this tests within-mode diagnosability;
        // if M_faulty != M_normal this tests cross-mode indistinguishability P_{M_faulty}(st) = P_{M_normal}(w).
        for (var i = 0; i < modes.Length; i++)
        {
            var faultyUnobs = new HashSet<AbstractEvent>(baseUnobs);
            foreach (var e in modes[i]) faultyUnobs.Add(e);

            for (var j = 0; j < modes.Length; j++)
            {
                var normalUnobs = new HashSet<AbstractEvent>(baseUnobs);
                foreach (var e in modes[j]) normalUnobs.Add(e);

                var witness = VerifyCrossModePair(indexed, faults, faultyUnobs, normalUnobs);
                if (witness != null)
                {
                    return new RobustDiagnosisResult(
                        false,
                        witness.Value.Prefix,
                        witness.Value.Cycle,
                        null,
                        modes[i].ToArray(),
                        modes[j].ToArray());
                }
            }
        }

        return new RobustDiagnosisResult(true, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());
    }

    /// <summary>
    /// Builds an online bank of partial diagnosers, one per admissible permanent sensor-failure mode.
    /// The online builder does not complete deadlocks.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="sensorFailureModes">The admissible permanent sensor-failure modes.</param>
    /// <returns>A <see cref="PermanentLossDiagnoserBank"/> fusing verdicts across all consistent modes.</returns>
    /// <exception cref="ArgumentNullException">Any argument or mode collection is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="sensorFailureModes"/> is empty or contains null events.</exception>
    public static PermanentLossDiagnoserBank BuildPermanentLossDiagnoserBank(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> sensorFailureModes)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (sensorFailureModes == null) throw new ArgumentNullException(nameof(sensorFailureModes));
        if (sensorFailureModes.Count == 0)
            throw new ArgumentException("At least one sensor-failure mode is required.", nameof(sensorFailureModes));

        var faults = RepeatedFaultDiagnosisAlgorithms.ToEventSet(faultEvents, nameof(faultEvents));
        var baseUnobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var indexed = RepeatedFaultDiagnosisAlgorithms.IndexedPlant.Build(plant);

        var modeList = new IReadOnlyCollection<AbstractEvent>[sensorFailureModes.Count];
        var diagnosers = new RepeatedFaultDiagnoser[sensorFailureModes.Count];

        for (var i = 0; i < sensorFailureModes.Count; i++)
        {
            var mode = RepeatedFaultDiagnosisAlgorithms.ToEventSet(sensorFailureModes[i], nameof(sensorFailureModes));
            modeList[i] = mode.ToArray();

            var modeUnobs = new HashSet<AbstractEvent>(baseUnobs);
            foreach (var e in mode) modeUnobs.Add(e);

            var built = RepeatedFaultDiagnosisAlgorithms.BuildDiagnoserInternal(
                indexed, faults, modeUnobs, 1, $"PartialDiagnoser_M{i}({plant.Name})");
            diagnosers[i] = built.Diagnoser;
        }

        return new PermanentLossDiagnoserBank(modeList, diagnosers);
    }

    /// <summary>
    /// Builds the FR-diagnoser for detecting past intermittent sensor faults on <paramref name="sensorFaultEvents"/>,
    /// where the unobservable fault event is a missed observation of a measured sensor event.
    /// FR tracks whether any listed sensor has ever failed, even after recovery (Automatica 2017, Definition 4).
    /// The online builder does not complete deadlocks.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> detecting whether at least one intermittent sensor fault occurred.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">Any event collection contains null.</exception>
    public static RepeatedFaultDiagnoser BuildIntermittentSensorFaultDiagnoser(
        DFA plant,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var unobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var dilation = DilateForIntermittentLoss(plant, sensorFaultEvents);

        var sensorFaultShadowEvents = new HashSet<AbstractEvent>(dilation.ShadowEvents);
        var dilatedUnobs = new HashSet<AbstractEvent>(unobs);
        foreach (var s in sensorFaultShadowEvents) dilatedUnobs.Add(s);

        var indexed = RepeatedFaultDiagnosisAlgorithms.IndexedPlant.Build(dilation.DilatedAutomaton);
        var built = RepeatedFaultDiagnosisAlgorithms.BuildDiagnoserInternal(
            indexed, sensorFaultShadowEvents, dilatedUnobs, 1, $"IntermittentSensorFaultDiagnoser({plant.Name})");
        return built.Diagnoser;
    }

    /// <summary>
    /// Verifies FR-diagnosability of intermittent sensor faults using either the single-site verifier at kappa = 1
    /// or the diagnoser-based test.
    /// FR means a past miss by any listed sensor; recovery does not clear the fault (Automatica 2017, Definition 4).
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <param name="method">The verifier (default, one site and kappa = 1) or the worst-case exponential diagnoser test.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> with the dilated model and a witness when false.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">Any event collection contains null.</exception>
    public static RobustDiagnosisResult IsIntermittentSensorFaultDiagnosable(
        DFA plant,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var unobs = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var dilation = DilateForIntermittentLoss(plant, sensorFaultEvents);

        var sensorFaultShadowEvents = new HashSet<AbstractEvent>(dilation.ShadowEvents);
        var dilatedUnobs = new HashSet<AbstractEvent>(unobs);
        foreach (var s in sensorFaultShadowEvents) dilatedUnobs.Add(s);

        var res = RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultDiagnosable(
            dilation.DilatedAutomaton, sensorFaultShadowEvents, dilatedUnobs, 1, method);
        return new RobustDiagnosisResult(dilation, res.IsDiagnosable, res.WitnessPrefix, res.WitnessCycle);
    }

    /// <summary>Tests F-diagnosability: can a persistent, unrecovered failure be detected for every sensor?</summary>
    /// <remarks>Carvalho, Moreira and Basilio (Automatica 2017), Definition 4 and Theorem 1.
    /// Each sensor is tested separately with all shadows hidden. Verification adds fresh silent self-loops
    /// at deadlocks; an empty cycle on failure denotes a deadlock at the end of the prefix.</remarks>
    /// <param name="plant">The deterministic plant, left unchanged.</param>
    /// <param name="unobservableEvents">Inherently unobservable events.</param>
    /// <param name="sensorFaultEvents">Observable events whose reports may be lost.</param>
    /// <returns>The verdict and, on failure, a sensor and a dilated witness staying in F.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null or a sensor is inherently unobservable.</exception>
    public static RobustDiagnosisResult IsIntermittentSensorFaultFDiagnosable(DFA plant,
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents) =>
        VerifySensorStatus(plant, unobservableEvents, sensorFaultEvents, IntermittentSensorStatus.F);

    /// <summary>Tests R-diagnosability: can a sustained recovery after failure be detected for every sensor?</summary>
    /// <remarks>Carvalho, Moreira and Basilio (Automatica 2017), Definition 4 and Theorem 1.
    /// Each sensor is tested separately with all shadows hidden. Verification adds fresh silent self-loops
    /// at deadlocks; an empty cycle on failure denotes a deadlock at the end of the prefix.</remarks>
    /// <param name="plant">The deterministic plant, left unchanged.</param>
    /// <param name="unobservableEvents">Inherently unobservable events.</param>
    /// <param name="sensorFaultEvents">Observable events whose reports may be lost.</param>
    /// <returns>The verdict and, on failure, a sensor and a dilated witness staying in R.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null or a sensor is inherently unobservable.</exception>
    public static RobustDiagnosisResult IsIntermittentSensorFaultRDiagnosable(DFA plant,
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents) =>
        VerifySensorStatus(plant, unobservableEvents, sensorFaultEvents, IntermittentSensorStatus.R);

    /// <summary>Builds the per-sensor N/F/R observers of Carvalho, Moreira and Basilio (Automatica 2017),
    /// Fig. 2 and Eqs. (2)–(3), without completing deadlocks.</summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="unobservableEvents">Inherently unobservable events.</param>
    /// <param name="sensorFaultEvents">One or more observable events whose reports may be lost.</param>
    /// <returns>Online status estimates for each sensor, treating all other shadows as ordinary hidden events.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null, no sensors are supplied or a sensor is inherently unobservable.</exception>
    public static IntermittentSensorFaultStatusDiagnoser BuildIntermittentSensorFaultStatusDiagnoser(DFA plant,
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents)
    {
        var (dilation, hidden) = PrepareSensors(plant, unobservableEvents, sensorFaultEvents);
        if (dilation.ShadowEventMap.Count == 0)
            throw new ArgumentException("At least one sensor is required.", nameof(sensorFaultEvents));

        var indexed = IndexedPlant.Build(dilation.DilatedAutomaton);
        var observers = new Dictionary<AbstractEvent, ProjectedObserver<SensorState>>();
        foreach (var pair in dilation.ShadowEventMap)
        {
            IEnumerable<(AbstractEvent, SensorState)> Moves(SensorState state)
            {
                foreach (var (e, dest) in indexed.Outgoing[state.State])
                {
                    var ev = indexed.Events[e];
                    yield return (ev, (dest, UpdateStatus(state.Status, ev, pair.Key, pair.Value)));
                }
            }
            var initial = (indexed.InitialStateId, IntermittentSensorStatus.N);
            observers.Add(pair.Key, new ProjectedObserver<SensorState>(new[] { initial }, hidden, Moves));
        }
        return new IntermittentSensorFaultStatusDiagnoser(observers);
    }

    private static (IntermittentLossDilationResult Dilation, HashSet<AbstractEvent> Hidden) PrepareSensors(
        DFA plant, IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var hidden = RepeatedFaultDiagnosisAlgorithms.ToEventSet(unobservableEvents, nameof(unobservableEvents));
        var dilation = DilateForIntermittentLoss(plant, sensorFaultEvents);
        if (hidden.Overlaps(dilation.ShadowEventMap.Keys))
            throw new ArgumentException("Sensor events must be observable.", nameof(sensorFaultEvents));
        hidden.UnionWith(dilation.ShadowEvents);
        return (dilation, hidden);
    }

    private static IntermittentSensorStatus UpdateStatus(IntermittentSensorStatus current, AbstractEvent ev,
        AbstractEvent sensor, AbstractEvent shadow)
    {
        if (ev == shadow) return IntermittentSensorStatus.F;
        if (ev == sensor && current == IntermittentSensorStatus.F) return IntermittentSensorStatus.R;
        return current;
    }

    private static RobustDiagnosisResult VerifySensorStatus(DFA plant, IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents, IntermittentSensorStatus target)
    {
        var (dilation, hidden) = PrepareSensors(plant, unobservableEvents, sensorFaultEvents);
        var indexed = IndexedPlant.BuildForVerification(dilation.DilatedAutomaton, new HashSet<AbstractEvent>(dilation.ShadowEvents));
        foreach (var pair in dilation.ShadowEventMap)
        {
            var witness = FindSensorCycle(indexed, hidden, pair.Key, pair.Value, target);
            if (witness != null)
                return new RobustDiagnosisResult(dilation, false, witness.Value.Prefix, witness.Value.Cycle, pair.Key);
        }
        return new RobustDiagnosisResult(dilation, true, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());
    }

    // Reachable pairs of equally observed labelled runs (Automatica 2017, Definitions 7–8).
    // Close the right run initially and after each report. Every edge then advances the left run:
    // hidden left cycles count, whereas unbounded silent motion on the right alone cannot count.
    private static (AbstractEvent[] Prefix, AbstractEvent[] Cycle)? FindSensorCycle(IndexedPlant plant,
        HashSet<AbstractEvent> hidden, AbstractEvent sensor, AbstractEvent shadow, IntermittentSensorStatus target)
    {
        SensorState Step(SensorState state, int e, int dest) =>
            (dest, UpdateStatus(state.Status, plant.Events[e], sensor, shadow));

        var closures = new Dictionary<SensorState, HashSet<SensorState>>();
        HashSet<SensorState> Closure(SensorState seed)
        {
            if (closures.TryGetValue(seed, out var known)) return known;
            var reached = new HashSet<SensorState> { seed };
            var pending = new Stack<SensorState>();
            pending.Push(seed);
            while (pending.Count != 0)
            {
                var current = pending.Pop();
                foreach (var (e, dest) in plant.Outgoing[current.State])
                {
                    if (!plant.IsHidden(e, hidden)) continue;
                    var next = Step(current, e, dest);
                    if (reached.Add(next)) pending.Push(next);
                }
            }
            return closures[seed] = reached;
        }

        var ids = new Dictionary<(SensorState, SensorState), int>();
        var pairs = new List<(SensorState Left, SensorState Right)>();
        var parents = new List<(int From, int EventId)>();
        var adj = new List<List<(int EventId, int To)>>();
        var eligible = new List<bool>();
        int Intern(SensorState left, SensorState right, int parent, int eventId)
        {
            if (ids.TryGetValue((left, right), out var id)) return id;
            id = pairs.Count;
            ids.Add((left, right), id);
            pairs.Add((left, right));
            parents.Add((parent, eventId));
            adj.Add(new List<(int, int)>());
            // An F-cycle must compete with N or R throughout. On an R-cycle the right
            // run may alternate between F and R, but it must visit a non-R label.
            eligible.Add(left.Status == target && (target == IntermittentSensorStatus.R || right.Status != target));
            return id;
        }

        var initial = (plant.InitialStateId, IntermittentSensorStatus.N);
        foreach (var right in Closure(initial)) Intern(initial, right, -1, -1);
        for (var i = 0; i < pairs.Count; i++)
        {
            var (left, right) = pairs[i];
            foreach (var (e, dest) in plant.Outgoing[left.State])
            {
                var next = Step(left, e, dest);
                if (plant.IsHidden(e, hidden))
                {
                    adj[i].Add((e, Intern(next, right, i, e)));
                    continue;
                }
                foreach (var (report, otherDest) in plant.Outgoing[right.State])
                {
                    if (report != e) continue;
                    foreach (var other in Closure(Step(right, e, otherDest)))
                        adj[i].Add((e, Intern(next, other, i, e)));
                }
            }
        }
        return RepeatedFaultDiagnosisAlgorithms.FindTargetCycle(pairs.Count, eligible, adj, parents, plant,
            i => pairs[i].Right.Status != target);
    }

    private static (AbstractEvent[] Prefix, AbstractEvent[] Cycle)? VerifyCrossModePair(
        RepeatedFaultDiagnosisAlgorithms.IndexedPlant plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent> faultyUnobs,
        HashSet<AbstractEvent> normalUnobs)
    {
        if (plant.States.Length == 0 || plant.InitialStateId < 0) return null;

        var numEvents = plant.Events.Length;
        var isFault = new bool[numEvents];
        var isFaultyUnobs = new bool[numEvents];
        var isNormalUnobs = new bool[numEvents];
        var anyFault = false;

        for (var e = 0; e < numEvents; e++)
        {
            var ev = plant.Events[e];
            isFault[e] = faults.Contains(ev);
            if (isFault[e]) anyFault = true;
            isFaultyUnobs[e] = plant.IsHidden(e, faultyUnobs);
            isNormalUnobs[e] = plant.IsHidden(e, normalUnobs);
        }
        if (!anyFault) return null;

        var matchCache = new Dictionary<(int NormalState, int EventId), int[]>();

        int[] MatchNormal(int xNorm, int evId)
        {
            var key = (xNorm, evId);
            if (matchCache.TryGetValue(key, out var cached)) return cached;

            // If evId is unobservable in the faulty mode, it emits nothing to match on the normal side.
            if (isFaultyUnobs[evId])
                return matchCache[key] = new[] { xNorm };

            // evId is observable in the faulty mode; it MUST also be observable in the normal mode to be matched.
            if (isNormalUnobs[evId])
                return matchCache[key] = Array.Empty<int>();

            var destinations = new HashSet<int>();
            var visited = new HashSet<int> { xNorm };
            var stack = new Stack<int>();
            stack.Push(xNorm);

            while (stack.Count > 0)
            {
                var u = stack.Pop();
                var edges = plant.Outgoing[u];
                for (var i = 0; i < edges.Count; i++)
                {
                    var (e, dest) = edges[i];
                    if (isFault[e]) continue; // Normal run cannot contain faults.
                    if (e == evId)
                    {
                        destinations.Add(dest);
                    }
                    else if (isNormalUnobs[e] && visited.Add(dest))
                    {
                        stack.Push(dest);
                    }
                }
            }

            var arr = destinations.ToArray();
            matchCache[key] = arr;
            return arr;
        }

        // State key: (xFaulty, failed, xNormal)
        var stateMap = new Dictionary<(int, bool, int), int>();
        var states = new List<(int Faulty, bool Failed, int Normal)>();
        var parents = new List<(int From, int EventId)>();
        var adj = new List<List<(int EventId, int To)>>();
        var isTarget = new List<bool>();

        int Intern(int xf, bool failed, int xn, int from, int evId)
        {
            var key = (xf, failed, xn);
            if (stateMap.TryGetValue(key, out var id)) return id;
            id = states.Count;
            stateMap[key] = id;
            states.Add(key);
            parents.Add((from, evId));
            adj.Add(new List<(int, int)>());
            isTarget.Add(failed);
            return id;
        }

        Intern(plant.InitialStateId, false, plant.InitialStateId, -1, -1);

        for (var i = 0; i < states.Count; i++)
        {
            var (xf, failed, xn) = states[i];
            var edges = plant.Outgoing[xf];
            for (var j = 0; j < edges.Count; j++)
            {
                var (e, destF) = edges[j];
                var nextFailed = failed || isFault[e];
                var matches = MatchNormal(xn, e);
                for (var k = 0; k < matches.Length; k++)
                {
                    var nextId = Intern(destF, nextFailed, matches[k], i, e);
                    adj[i].Add((e, nextId));
                }
            }
        }

        return RepeatedFaultDiagnosisAlgorithms.FindTargetCycle(states.Count, isTarget, adj, parents, plant);
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Constructs the dilated automaton for intermittent loss of observations.</summary>
    /// <param name="intermittentLossEvents">Observable events whose occurrences may intermittently go unobserved.</param>
    /// <returns>An <see cref="IntermittentLossDilationResult"/> containing the dilated automaton and shadow event maps.</returns>
    public IntermittentLossDilationResult DilateForIntermittentLoss(IEnumerable<AbstractEvent> intermittentLossEvents) =>
        RobustDiagnosisAlgorithms.DilateForIntermittentLoss(this, intermittentLossEvents);

    /// <summary>Verifies robust diagnosability against intermittent loss of observations.
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.</summary>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="intermittentLossEvents">Observable events susceptible to intermittent observation loss.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> with the dilated automaton and a witness when false.</returns>
    public RobustDiagnosisResult IsRobustlyDiagnosableAgainstIntermittentLoss(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> intermittentLossEvents) =>
        RobustDiagnosisAlgorithms.IsRobustlyDiagnosableAgainstIntermittentLoss(
            this, faultEvents, unobservableEvents, intermittentLossEvents);

    /// <summary>Builds the robust online diagnoser against intermittent loss of observations.
    /// The online builder does not complete deadlocks.</summary>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="intermittentLossEvents">Observable events susceptible to intermittent observation loss.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> operating on the observable alphabet of this plant.</returns>
    public RepeatedFaultDiagnoser BuildRobustIntermittentDiagnoser(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> intermittentLossEvents) =>
        RobustDiagnosisAlgorithms.BuildRobustIntermittentDiagnoser(
            this, faultEvents, unobservableEvents, intermittentLossEvents);

    /// <summary>Verifies robust diagnosability against permanent loss of any subset of vulnerable sensor events.
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.
    /// The all-subsets reduction reports the worst case V for both modes, not necessarily the original pair.</summary>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="vulnerableSensorEvents">Observable sensor events that may permanently fail in any combination.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> indicating robust diagnosability across all sensor-loss subsets.</returns>
    public RobustDiagnosisResult IsRobustlyDiagnosableAgainstPermanentLoss(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> vulnerableSensorEvents) =>
        RobustDiagnosisAlgorithms.IsRobustlyDiagnosableAgainstPermanentLoss(
            this, faultEvents, unobservableEvents, vulnerableSensorEvents);

    /// <summary>Verifies robust diagnosability against permanent loss of observations across explicit sensor-failure modes.
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.</summary>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="sensorFailureModes">The admissible permanent sensor-loss modes.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> reporting the conflicting mode pair and witness when false.</returns>
    public RobustDiagnosisResult IsRobustlyDiagnosableAgainstPermanentLoss(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> sensorFailureModes) =>
        RobustDiagnosisAlgorithms.IsRobustlyDiagnosableAgainstPermanentLoss(
            this, faultEvents, unobservableEvents, sensorFailureModes);

    /// <summary>Builds an online bank of partial diagnosers for permanent sensor-failure modes.
    /// The online builder does not complete deadlocks.</summary>
    /// <param name="faultEvents">Plant faults treated jointly at threshold one. Use one fault per call for per-type analysis.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="sensorFailureModes">The admissible permanent sensor-failure modes.</param>
    /// <returns>A <see cref="PermanentLossDiagnoserBank"/> fusing verdicts across all consistent modes.</returns>
    public PermanentLossDiagnoserBank BuildPermanentLossDiagnoserBank(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> sensorFailureModes) =>
        RobustDiagnosisAlgorithms.BuildPermanentLossDiagnoserBank(
            this, faultEvents, unobservableEvents, sensorFailureModes);

    /// <summary>Builds the FR-diagnoser for a past miss by any listed sensor, even after recovery.
    /// The online builder does not complete deadlocks.</summary>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> detecting intermittent sensor faults.</returns>
    public RepeatedFaultDiagnoser BuildIntermittentSensorFaultDiagnoser(
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents) =>
        RobustDiagnosisAlgorithms.BuildIntermittentSensorFaultDiagnoser(this, unobservableEvents, sensorFaultEvents);

    /// <inheritdoc cref="RobustDiagnosisAlgorithms.IsIntermittentSensorFaultFDiagnosable"/>
    public RobustDiagnosisResult IsIntermittentSensorFaultFDiagnosable(
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents) =>
        RobustDiagnosisAlgorithms.IsIntermittentSensorFaultFDiagnosable(this, unobservableEvents, sensorFaultEvents);

    /// <inheritdoc cref="RobustDiagnosisAlgorithms.IsIntermittentSensorFaultRDiagnosable"/>
    public RobustDiagnosisResult IsIntermittentSensorFaultRDiagnosable(
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents) =>
        RobustDiagnosisAlgorithms.IsIntermittentSensorFaultRDiagnosable(this, unobservableEvents, sensorFaultEvents);

    /// <inheritdoc cref="RobustDiagnosisAlgorithms.BuildIntermittentSensorFaultStatusDiagnoser"/>
    public IntermittentSensorFaultStatusDiagnoser BuildIntermittentSensorFaultStatusDiagnoser(
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractEvent> sensorFaultEvents) =>
        RobustDiagnosisAlgorithms.BuildIntermittentSensorFaultStatusDiagnoser(this, unobservableEvents, sensorFaultEvents);

    /// <summary>Tests FR-diagnosability: has any listed sensor ever missed a report, even if it recovered?
    /// Verification adds silent self-loops at deadlocks, hidden in every mode and omitted from witnesses.</summary>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <param name="method">The verifier (default, one site and kappa = 1) or the worst-case exponential diagnoser test.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> with the dilated model and a witness when false.</returns>
    public RobustDiagnosisResult IsIntermittentSensorFaultDiagnosable(
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        RobustDiagnosisAlgorithms.IsIntermittentSensorFaultDiagnosable(this, unobservableEvents, sensorFaultEvents, method);
}
