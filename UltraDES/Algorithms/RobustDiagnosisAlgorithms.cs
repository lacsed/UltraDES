#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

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
public sealed class RobustDiagnosisResult
{
    /// <summary>Creates a robust diagnosis verification result.</summary>
    /// <param name="isDiagnosable">Whether the tested diagnosability property holds.</param>
    /// <param name="witnessPrefix">The event prefix reaching an indeterminate cycle when false, or empty.</param>
    /// <param name="witnessCycle">The non-empty indeterminate cycle when false, or empty.</param>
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

    /// <summary>Gets a prefix trace reaching an indeterminate cycle when <see cref="IsDiagnosable"/> is false.</summary>
    public IReadOnlyList<AbstractEvent> WitnessPrefix { get; }

    /// <summary>Gets a non-empty indeterminate cycle trace when <see cref="IsDiagnosable"/> is false.</summary>
    public IReadOnlyList<AbstractEvent> WitnessCycle { get; }

    /// <summary>Gets the concatenation of <see cref="WitnessPrefix"/> and <see cref="WitnessCycle"/>.</summary>
    public IReadOnlyList<AbstractEvent> WitnessTrace { get; }

    /// <summary>Gets the dilated automaton constructed for intermittent loss or intermittent sensor fault analysis, if applicable.</summary>
    public DFA? DilatedAutomaton { get; }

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
/// "Robust diagnosis of discrete event systems against permanent loss of observations,"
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
/// References:
/// <list type="bullet">
/// <item><description>
/// L. K. Carvalho, J. C. Basilio, and M. V. Moreira, "Robust diagnosis of discrete event systems against
/// intermittent loss of observations," Automatica, 48(9):2068–2078, 2012, doi:10.1016/j.automatica.2012.06.042.
/// </description></item>
/// <item><description>
/// L. K. Carvalho, M. V. Moreira, J. C. Basilio, and S. Lafortune, "Robust diagnosis of discrete event systems against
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
    /// and a polynomial-time verifier.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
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

        var indexed = RepeatedFaultDiagnosisAlgorithms.IndexedPlant.Build(dilation.DilatedAutomaton);
        var res = RepeatedFaultDiagnosisAlgorithms.VerifyCodiagnosableVerifier(indexed, dilatedFaults, new[] { dilatedUnobs }, 1);
        return new RobustDiagnosisResult(res.IsDiagnosable, res.WitnessPrefix, res.WitnessCycle, dilation.DilatedAutomaton);
    }

    /// <summary>
    /// Builds the robust online diagnoser against intermittent loss of observations on the dilated plant model.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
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
    /// in polynomial time without enumerating all <c>2^|V|</c> subsets.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="vulnerableSensorEvents">Observable sensor events that may permanently fail in any combination.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> indicating robust diagnosability across all <c>2^|V|</c> sensor-loss subsets.</returns>
    /// <remarks>
    /// Because all subsets of <paramref name="vulnerableSensorEvents"/> are admissible failure modes, both within-mode
    /// and cross-mode confusion across <c>2^|V|</c> modes reduce exactly to a single polynomial-time verifier with
    /// unobservable alphabet <c>unobservableEvents ∪ vulnerableSensorEvents</c>.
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

        var indexed = RepeatedFaultDiagnosisAlgorithms.IndexedPlant.Build(plant);
        var res = RepeatedFaultDiagnosisAlgorithms.VerifyCodiagnosableVerifier(indexed, faults, new[] { worstCaseUnobs }, 1);
        if (res.IsDiagnosable)
            return new RobustDiagnosisResult(true, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var vulnArray = vuln.ToArray();
        return new RobustDiagnosisResult(false, res.WitnessPrefix, res.WitnessCycle, null, vulnArray, vulnArray);
    }

    /// <summary>
    /// Verifies robust diagnosability against permanent loss of observations across an explicit family
    /// of permanent sensor-failure modes, checking both within-mode and cross-mode indistinguishability
    /// in polynomial time per mode pair.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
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

        var indexed = RepeatedFaultDiagnosisAlgorithms.IndexedPlant.Build(plant);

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
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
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
    /// Builds the diagnoser for detecting intermittent sensor faults on <paramref name="sensorFaultEvents"/>,
    /// where the unobservable fault event is a missed observation of a measured sensor event.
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
    /// Verifies diagnosability of intermittent sensor faults using either a polynomial-time verifier
    /// or the diagnoser-based test.
    /// </summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <param name="method">The verification method (polynomial verifier or diagnoser-based).</param>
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
        return new RobustDiagnosisResult(res.IsDiagnosable, res.WitnessPrefix, res.WitnessCycle, dilation.DilatedAutomaton);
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
            isFaultyUnobs[e] = faultyUnobs.Contains(ev);
            isNormalUnobs[e] = normalUnobs.Contains(ev);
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

        return RepeatedFaultDiagnosisAlgorithms.FindTargetCycle(states.Count, isTarget, adj, parents, plant.Events);
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Constructs the dilated automaton for intermittent loss of observations.</summary>
    /// <param name="intermittentLossEvents">Observable events whose occurrences may intermittently go unobserved.</param>
    /// <returns>An <see cref="IntermittentLossDilationResult"/> containing the dilated automaton and shadow event maps.</returns>
    public IntermittentLossDilationResult DilateForIntermittentLoss(IEnumerable<AbstractEvent> intermittentLossEvents) =>
        RobustDiagnosisAlgorithms.DilateForIntermittentLoss(this, intermittentLossEvents);

    /// <summary>Verifies robust diagnosability against intermittent loss of observations.</summary>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="intermittentLossEvents">Observable events susceptible to intermittent observation loss.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> with the dilated automaton and a witness when false.</returns>
    public RobustDiagnosisResult IsRobustlyDiagnosableAgainstIntermittentLoss(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> intermittentLossEvents) =>
        RobustDiagnosisAlgorithms.IsRobustlyDiagnosableAgainstIntermittentLoss(
            this, faultEvents, unobservableEvents, intermittentLossEvents);

    /// <summary>Builds the robust online diagnoser against intermittent loss of observations.</summary>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="intermittentLossEvents">Observable events susceptible to intermittent observation loss.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> operating on the observable alphabet of this plant.</returns>
    public RepeatedFaultDiagnoser BuildRobustIntermittentDiagnoser(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> intermittentLossEvents) =>
        RobustDiagnosisAlgorithms.BuildRobustIntermittentDiagnoser(
            this, faultEvents, unobservableEvents, intermittentLossEvents);

    /// <summary>Verifies robust diagnosability against permanent loss of any subset of vulnerable sensor events.</summary>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="vulnerableSensorEvents">Observable sensor events that may permanently fail in any combination.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> indicating robust diagnosability across all sensor-loss subsets.</returns>
    public RobustDiagnosisResult IsRobustlyDiagnosableAgainstPermanentLoss(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> vulnerableSensorEvents) =>
        RobustDiagnosisAlgorithms.IsRobustlyDiagnosableAgainstPermanentLoss(
            this, faultEvents, unobservableEvents, vulnerableSensorEvents);

    /// <summary>Verifies robust diagnosability against permanent loss of observations across explicit sensor-failure modes.</summary>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="sensorFailureModes">The admissible permanent sensor-loss modes.</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> reporting the conflicting mode pair and witness when false.</returns>
    public RobustDiagnosisResult IsRobustlyDiagnosableAgainstPermanentLoss(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> sensorFailureModes) =>
        RobustDiagnosisAlgorithms.IsRobustlyDiagnosableAgainstPermanentLoss(
            this, faultEvents, unobservableEvents, sensorFailureModes);

    /// <summary>Builds an online bank of partial diagnosers for permanent sensor-failure modes.</summary>
    /// <param name="faultEvents">The plant fault events to diagnose.</param>
    /// <param name="unobservableEvents">The inherently unobservable events.</param>
    /// <param name="sensorFailureModes">The admissible permanent sensor-failure modes.</param>
    /// <returns>A <see cref="PermanentLossDiagnoserBank"/> fusing verdicts across all consistent modes.</returns>
    public PermanentLossDiagnoserBank BuildPermanentLossDiagnoserBank(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> sensorFailureModes) =>
        RobustDiagnosisAlgorithms.BuildPermanentLossDiagnoserBank(
            this, faultEvents, unobservableEvents, sensorFailureModes);

    /// <summary>Builds the diagnoser for intermittent sensor faults on the specified observable sensor events.</summary>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> detecting intermittent sensor faults.</returns>
    public RepeatedFaultDiagnoser BuildIntermittentSensorFaultDiagnoser(
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents) =>
        RobustDiagnosisAlgorithms.BuildIntermittentSensorFaultDiagnoser(this, unobservableEvents, sensorFaultEvents);

    /// <summary>Verifies diagnosability of intermittent sensor faults.</summary>
    /// <param name="unobservableEvents">The inherently unobservable events of the plant.</param>
    /// <param name="sensorFaultEvents">The observable sensor events subject to intermittent sensor faults.</param>
    /// <param name="method">The verification method (polynomial verifier or diagnoser-based).</param>
    /// <returns>A <see cref="RobustDiagnosisResult"/> with the dilated model and a witness when false.</returns>
    public RobustDiagnosisResult IsIntermittentSensorFaultDiagnosable(
        IEnumerable<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> sensorFaultEvents,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        RobustDiagnosisAlgorithms.IsIntermittentSensorFaultDiagnosable(this, unobservableEvents, sensorFaultEvents, method);
}
