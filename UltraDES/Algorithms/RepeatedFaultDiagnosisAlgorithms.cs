#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>Selects the verification strategy for repeated fault and sensor fault diagnosability.</summary>
public enum RepeatedFaultVerificationMethod
{
    /// <summary>Uses a verifier and Tarjan's SCC algorithm. Polynomial in plant size for fixed kappa and site count m;
    /// the verifier state bound is O(kappa^(m+1) |X|^(m+1)) (Silva and Basilio, IEEE TCyb 2026, Sec. IV).</summary>
    Verifier,

    /// <summary>Builds the observer and tests for indeterminate cycles. This centralized default is exponential
    /// in the worst case (Basilio and Silva, IEEE TAC 2025, Sec. V).</summary>
    Diagnoser
}

/// <summary>Describes the fault-count uncertainty of a single state in a repeated-fault diagnoser.</summary>
/// <remarks>
/// Each observer state in the <c>kappa</c>-diagnoser of Basilio and Silva (IEEE TAC, 2025) is a set of pairs
/// <c>(x, c)</c> where <c>x</c> is a plant state and <c>c</c> is the saturated fault count in <c>{0, ..., kappa}</c>.
/// </remarks>
public sealed class RepeatedFaultStateInfo
{
    /// <summary>Creates a state information record for a repeated-fault diagnoser state.</summary>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="componentStates">The labeled plant states <c>(state, count)</c> belonging to this observer state.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="componentStates"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="componentStates"/> is empty.</exception>
    public RepeatedFaultStateInfo(int kappa, IReadOnlyList<(AbstractState State, int FaultCount)> componentStates)
    {
        if (kappa < 1) throw new ArgumentOutOfRangeException(nameof(kappa), "Kappa must be at least 1.");
        if (componentStates == null) throw new ArgumentNullException(nameof(componentStates));
        if (componentStates.Count == 0)
            throw new ArgumentException("A diagnoser state must contain at least one component state.", nameof(componentStates));

        Kappa = kappa;
        ComponentStates = componentStates;
        var min = int.MaxValue;
        var max = int.MinValue;
        for (var i = 0; i < componentStates.Count; i++)
        {
            var c = componentStates[i].FaultCount;
            if (c < min) min = c;
            if (c > max) max = c;
        }
        MinFaultCount = min;
        MaxFaultCount = max;
    }

    /// <summary>Gets the target repetition threshold <c>kappa</c>.</summary>
    public int Kappa { get; }

    /// <summary>Gets the exact guaranteed minimum number of fault occurrences (<c>0..Kappa</c>) at this observer state.</summary>
    public int MinFaultCount { get; }

    /// <summary>Gets the maximum possible saturated number of fault occurrences (<c>0..Kappa</c>) at this observer state.</summary>
    public int MaxFaultCount { get; }

    /// <summary>Gets whether at least <c>Kappa</c> fault occurrences are guaranteed.</summary>
    public bool IsKappaCertain => MinFaultCount >= Kappa;

    /// <summary>Gets whether at least <c>Kappa</c> fault occurrences are possible but fewer than <c>Kappa</c> are also consistent.</summary>
    public bool IsKappaUncertain => MinFaultCount < Kappa && MaxFaultCount >= Kappa;

    /// <summary>Gets whether fewer than <c>Kappa</c> fault occurrences are guaranteed.</summary>
    public bool IsBelowKappaCertain => MaxFaultCount < Kappa;

    /// <summary>Gets the labeled plant states <c>(state, count)</c> comprising this diagnoser state.</summary>
    public IReadOnlyList<(AbstractState State, int FaultCount)> ComponentStates { get; }
}

/// <summary>Represents an online <c>kappa</c>-diagnoser automaton for repeated fault diagnosis.</summary>
/// <remarks>
/// Implements the <c>kappa</c>-diagnoser of J. C. Basilio and G. M. O. Silva, "A Diagnoser-Based Approach to Diagnosis
/// and Diagnosability of Repeated Faults of Discrete-Event Systems," IEEE Trans. Automatic Control, 70(8):5491–5498, 2025.
/// </remarks>
public sealed class RepeatedFaultDiagnoser
{
    private readonly Dictionary<AbstractState, RepeatedFaultStateInfo> _stateInfo;
    private readonly Dictionary<(AbstractState Origin, AbstractEvent Trigger), AbstractState> _transitionMap;

    internal RepeatedFaultDiagnoser(
        DFA automaton,
        int kappa,
        Dictionary<AbstractState, RepeatedFaultStateInfo> stateInfo,
        IReadOnlyCollection<AbstractEvent> faultEvents,
        IReadOnlyCollection<AbstractEvent> unobservableEvents)
    {
        Automaton = automaton;
        Kappa = kappa;
        _stateInfo = stateInfo;
        StateInfo = new ReadOnlyDictionary<AbstractState, RepeatedFaultStateInfo>(stateInfo);
        FaultEvents = faultEvents;
        UnobservableEvents = unobservableEvents;
        _transitionMap = new Dictionary<(AbstractState, AbstractEvent), AbstractState>();
        foreach (var t in automaton.Transitions)
            _transitionMap[(t.Origin, t.Trigger)] = t.Destination;
    }

    /// <summary>Gets the deterministic observer automaton over observable events.</summary>
    public DFA Automaton { get; }

    /// <summary>Gets the fault repetition threshold <c>kappa</c>.</summary>
    public int Kappa { get; }

    /// <summary>Gets the fault-count metadata for every reachable state of <see cref="Automaton"/>.</summary>
    public IReadOnlyDictionary<AbstractState, RepeatedFaultStateInfo> StateInfo { get; }

    /// <summary>Gets the fault events tracked by this diagnoser.</summary>
    public IReadOnlyCollection<AbstractEvent> FaultEvents { get; }

    /// <summary>Gets the unobservable events erased by this diagnoser.</summary>
    public IReadOnlyCollection<AbstractEvent> UnobservableEvents { get; }

    /// <summary>Gets the fault-count metadata for a given diagnoser state.</summary>
    /// <param name="diagnoserState">A state belonging to <see cref="Automaton"/>.</param>
    /// <returns>The fault-count metadata for <paramref name="diagnoserState"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="diagnoserState"/> is null.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="diagnoserState"/> is not a state of this diagnoser.</exception>
    public RepeatedFaultStateInfo GetStateInfo(AbstractState diagnoserState)
    {
        if (diagnoserState == null) throw new ArgumentNullException(nameof(diagnoserState));
        return _stateInfo[diagnoserState];
    }

    /// <summary>Runs online diagnosis on a sequence of observed events.</summary>
    /// <param name="observedTrace">The observed event sequence (events outside the observable alphabet are rejected).</param>
    /// <returns>
    /// The <see cref="RepeatedFaultStateInfo"/> reached after processing <paramref name="observedTrace"/>,
    /// or <see langword="null"/> if the observation sequence is not defined in the diagnoser.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="observedTrace"/> is null.</exception>
    public RepeatedFaultStateInfo? Diagnose(IEnumerable<AbstractEvent> observedTrace)
    {
        if (observedTrace == null) throw new ArgumentNullException(nameof(observedTrace));
        if (Automaton.Size == 0 || Automaton.InitialState == null) return null;

        var current = Automaton.InitialState;
        foreach (var ev in observedTrace)
        {
            if (ev == null) throw new ArgumentException("Observation trace must not contain null events.", nameof(observedTrace));
            if (!_transitionMap.TryGetValue((current, ev), out var next))
                return null;
            current = next;
        }
        return _stateInfo[current];
    }
}

/// <summary>Holds the outcome of a <c>kappa</c>-diagnosability or <c>kappa</c>-codiagnosability verification.</summary>
public sealed class RepeatedFaultDiagnosisResult
{
    /// <summary>Creates a repeated-fault verification result.</summary>
    /// <param name="isDiagnosable">Whether the plant is <c>kappa</c>-(co)diagnosable.</param>
    /// <param name="kappa">The fault repetition threshold tested.</param>
    /// <param name="witnessPrefix">The plant prefix reaching an indeterminate cycle or deadlock, or empty if diagnosable.</param>
    /// <param name="witnessCycle">The plant cycle remaining <c>kappa</c>-uncertain, or empty for success or a deadlock.</param>
    /// <param name="diagnoser">The constructed <c>kappa</c>-diagnoser when the diagnoser-based method was used.</param>
    public RepeatedFaultDiagnosisResult(
        bool isDiagnosable,
        int kappa,
        IReadOnlyList<AbstractEvent> witnessPrefix,
        IReadOnlyList<AbstractEvent> witnessCycle,
        RepeatedFaultDiagnoser? diagnoser = null)
    {
        IsDiagnosable = isDiagnosable;
        Kappa = kappa;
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
        Diagnoser = diagnoser;
    }

    /// <summary>Gets whether the plant is <c>kappa</c>-diagnosable (or <c>kappa</c>-codiagnosable).</summary>
    public bool IsDiagnosable { get; }

    /// <summary>Gets the repetition threshold <c>kappa</c> that was verified.</summary>
    public int Kappa { get; }

    /// <summary>Gets a plant event prefix reaching an indeterminate cycle or deadlock when <see cref="IsDiagnosable"/> is false.</summary>
    public IReadOnlyList<AbstractEvent> WitnessPrefix { get; }

    /// <summary>Gets the cycle sustaining uncertainty. On failure, an empty cycle means the prefix
    /// ends at a deadlock; the internal silent completion loop is omitted.</summary>
    public IReadOnlyList<AbstractEvent> WitnessCycle { get; }

    /// <summary>Gets the concatenation of <see cref="WitnessPrefix"/> and <see cref="WitnessCycle"/>.</summary>
    public IReadOnlyList<AbstractEvent> WitnessTrace { get; }

    /// <summary>Gets the <c>kappa</c>-diagnoser constructed during centralized diagnoser-based verification, if available.</summary>
    public RepeatedFaultDiagnoser? Diagnoser { get; }
}

/// <summary>
/// Implements centralized <c>kappa</c>-diagnosability and decentralized <c>kappa</c>-codiagnosability
/// of repeated faults in discrete-event systems.
/// </summary>
/// <remarks>
/// TAC 2025, Sec. II.B and TCyb 2026, Remark 1 analyze one unobservable fault type at a time,
/// leaving all other fault types unobservable. Counting a class jointly and accepting observable
/// faults (counted directly at sites that observe them) are UltraDES extensions.
/// Verification follows Silva and Basilio, footnote 1: each reachable deadlock receives a fresh
/// unobservable self-loop in a private graph. Online builders use the given plant unchanged.
/// References:
/// <list type="bullet">
/// <item><description>
/// J. C. Basilio and G. M. O. Silva, "A Diagnoser-Based Approach to Diagnosis and Diagnosability of Repeated Faults
/// of Discrete-Event Systems," IEEE Trans. Automatic Control, 70(8):5491–5498, 2025, doi:10.1109/TAC.2025.3546163.
/// </description></item>
/// <item><description>
/// G. M. O. Silva and J. C. Basilio, "Codiagnosability of Repeated Faults of Discrete Event Systems,"
/// IEEE Trans. Cybernetics, 2026, doi:10.1109/TCYB.2026.3756888.
/// </description></item>
/// </list>
/// </remarks>
public static class RepeatedFaultDiagnosisAlgorithms
{
    /// <summary>Builds the <c>kappa</c>-counting label automaton saturating fault occurrences at <c>0, 1, ..., kappa</c>.</summary>
    /// <param name="alphabet">The full event alphabet of the plant.</param>
    /// <param name="faultEvents">Events whose combined occurrences are counted; use a singleton for each fault type separately.</param>
    /// <param name="kappa">The saturation threshold (must be at least 1).</param>
    /// <returns>A deterministic automaton with <c>kappa + 1</c> states tracking saturated fault counts.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="alphabet"/> or <paramref name="faultEvents"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    public static DFA BuildKappaLabelAutomaton(
        IEnumerable<AbstractEvent> alphabet,
        IEnumerable<AbstractEvent> faultEvents,
        int kappa)
    {
        if (kappa < 1) throw new ArgumentOutOfRangeException(nameof(kappa), "Kappa must be at least 1.");
        var sigma = ToEventSet(alphabet, nameof(alphabet));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        foreach (var f in faults) sigma.Add(f);

        var states = new State[kappa + 1];
        for (var i = 0; i <= kappa; i++)
            states[i] = new State(i == 0 ? "N" : $"F{i}", Marking.Marked);

        var transitions = new List<Transition>();
        for (var i = 0; i <= kappa; i++)
        {
            foreach (var ev in sigma)
            {
                var next = faults.Contains(ev) ? Math.Min(kappa, i + 1) : i;
                transitions.Add(new Transition(states[i], ev, states[next]));
            }
        }

        return new DFA(transitions, states[0], $"A_kappa({kappa})");
    }

    /// <summary>Builds the <c>kappa</c>-diagnoser automaton for a single fault event.</summary>
    /// <remarks>No deadlock completion is performed. Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvent">The fault event whose repeated occurrences are diagnosed.</param>
    /// <param name="unobservableEvents">The unobservable event set.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> supporting online diagnosis and uncertainty inspection.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="unobservableEvents"/> contains null.</exception>
    public static RepeatedFaultDiagnoser BuildRepeatedFaultDiagnoser(
        DFA plant,
        AbstractEvent faultEvent,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa)
    {
        if (faultEvent == null) throw new ArgumentNullException(nameof(faultEvent));
        return BuildRepeatedFaultDiagnoser(plant, new[] { faultEvent }, unobservableEvents, kappa);
    }

    /// <summary>Builds the <c>kappa</c>-diagnoser automaton for a fault event class.</summary>
    /// <remarks>No deadlock completion is performed. Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="unobservableEvents">The unobservable event set.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> supporting online diagnosis and uncertainty inspection.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    public static RepeatedFaultDiagnoser BuildRepeatedFaultDiagnoser(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (kappa < 1) throw new ArgumentOutOfRangeException(nameof(kappa), "Kappa must be at least 1.");
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var unobs = ToEventSet(unobservableEvents, nameof(unobservableEvents));

        var plantGraph = IndexedPlant.Build(plant);
        var built = BuildDiagnoserInternal(plantGraph, faults, unobs, kappa, $"Diagnoser_k{kappa}({plant.Name})");
        return built.Diagnoser;
    }

    /// <summary>Tests centralized <c>kappa</c>-diagnosability for a single fault event.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvent">The fault event to diagnose.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method (default: diagnoser, exponential in the worst case).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="unobservableEvents"/> contains null.</exception>
    public static RepeatedFaultDiagnosisResult IsRepeatedFaultDiagnosable(
        DFA plant,
        AbstractEvent faultEvent,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser)
    {
        if (faultEvent == null) throw new ArgumentNullException(nameof(faultEvent));
        return IsRepeatedFaultDiagnosable(plant, new[] { faultEvent }, unobservableEvents, kappa, method);
    }

    /// <summary>Tests centralized <c>kappa</c>-diagnosability for a fault event class.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method (default: diagnoser, exponential in the worst case).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    public static RepeatedFaultDiagnosisResult IsRepeatedFaultDiagnosable(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (kappa < 1) throw new ArgumentOutOfRangeException(nameof(kappa), "Kappa must be at least 1.");
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var unobs = ToEventSet(unobservableEvents, nameof(unobservableEvents));

        if (plant.Size == 0)
            return new RepeatedFaultDiagnosisResult(true, kappa, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var plantGraph = IndexedPlant.BuildForVerification(plant, faults);
        if (method == RepeatedFaultVerificationMethod.Diagnoser)
            return VerifyCentralizedDiagnoser(plantGraph, faults, unobs, kappa, plant.Name);

        return VerifyCodiagnosableVerifier(plantGraph, faults, new[] { unobs }, kappa);
    }

    /// <summary>Alias for <see cref="IsRepeatedFaultDiagnosable(DFA, AbstractEvent, IEnumerable{AbstractEvent}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvent">The fault event to diagnose.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public static RepeatedFaultDiagnosisResult IsKappaDiagnosable(
        DFA plant,
        AbstractEvent faultEvent,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser) =>
        IsRepeatedFaultDiagnosable(plant, faultEvent, unobservableEvents, kappa, method);

    /// <summary>Alias for <see cref="IsRepeatedFaultDiagnosable(DFA, IEnumerable{AbstractEvent}, IEnumerable{AbstractEvent}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public static RepeatedFaultDiagnosisResult IsKappaDiagnosable(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser) =>
        IsRepeatedFaultDiagnosable(plant, faultEvents, unobservableEvents, kappa, method);

    /// <summary>Tests decentralized <c>kappa</c>-codiagnosability for a single fault event across multiple local sites.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvent">The fault event to codiagnose.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method (default: verifier, polynomial for fixed kappa and site count).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    /// <exception cref="ArgumentNullException">Any argument or site alphabet is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException">No sites are provided or an event collection contains null.</exception>
    public static RepeatedFaultDiagnosisResult IsRepeatedFaultCodiagnosable(
        DFA plant,
        AbstractEvent faultEvent,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier)
    {
        if (faultEvent == null) throw new ArgumentNullException(nameof(faultEvent));
        return IsRepeatedFaultCodiagnosable(plant, new[] { faultEvent }, siteUnobservableEvents, kappa, method);
    }

    /// <summary>Tests decentralized <c>kappa</c>-codiagnosability for a fault event class across multiple local sites.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method (default: verifier, polynomial for fixed kappa and site count).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    /// <exception cref="ArgumentNullException">Any argument or site alphabet is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kappa"/> is less than 1.</exception>
    /// <exception cref="ArgumentException">No sites are provided or an event collection contains null.</exception>
    public static RepeatedFaultDiagnosisResult IsRepeatedFaultCodiagnosable(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (siteUnobservableEvents == null) throw new ArgumentNullException(nameof(siteUnobservableEvents));
        if (siteUnobservableEvents.Count == 0)
            throw new ArgumentException("At least one local observation site is required.", nameof(siteUnobservableEvents));
        if (kappa < 1) throw new ArgumentOutOfRangeException(nameof(kappa), "Kappa must be at least 1.");

        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var sites = new HashSet<AbstractEvent>[siteUnobservableEvents.Count];
        for (var i = 0; i < siteUnobservableEvents.Count; i++)
            sites[i] = ToEventSet(siteUnobservableEvents[i], nameof(siteUnobservableEvents));

        if (plant.Size == 0)
            return new RepeatedFaultDiagnosisResult(true, kappa, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var plantGraph = IndexedPlant.BuildForVerification(plant, faults);
        if (method == RepeatedFaultVerificationMethod.Diagnoser)
            return VerifyCodiagnosableDiagnoser(plantGraph, faults, sites, kappa, plant.Name);

        return VerifyCodiagnosableVerifier(plantGraph, faults, sites, kappa);
    }

    /// <summary>Alias for <see cref="IsRepeatedFaultCodiagnosable(DFA, AbstractEvent, IReadOnlyList{IEnumerable{AbstractEvent}}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvent">The fault event to codiagnose.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public static RepeatedFaultDiagnosisResult IsKappaCodiagnosable(
        DFA plant,
        AbstractEvent faultEvent,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        IsRepeatedFaultCodiagnosable(plant, faultEvent, siteUnobservableEvents, kappa, method);

    /// <summary>Alias for <see cref="IsRepeatedFaultCodiagnosable(DFA, IEnumerable{AbstractEvent}, IReadOnlyList{IEnumerable{AbstractEvent}}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public static RepeatedFaultDiagnosisResult IsKappaCodiagnosable(
        DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        IsRepeatedFaultCodiagnosable(plant, faultEvents, siteUnobservableEvents, kappa, method);

    internal static HashSet<AbstractEvent> ToEventSet(IEnumerable<AbstractEvent> events, string paramName)
    {
        if (events == null) throw new ArgumentNullException(paramName);
        var set = new HashSet<AbstractEvent>();
        foreach (var ev in events)
        {
            if (ev == null) throw new ArgumentException("Event collections must not contain null.", paramName);
            set.Add(ev);
        }
        return set;
    }

    internal sealed class IndexedPlant
    {
        public AbstractState[] States { get; }
        public AbstractEvent[] Events { get; }
        public Dictionary<AbstractEvent, int> EventIds { get; }
        public int InitialStateId { get; }
        public List<(int EventId, int Dest)>[] Outgoing { get; }
        public int CompletionEventId { get; private set; } = -1;

        public bool IsHidden(int eventId, HashSet<AbstractEvent> hidden) =>
            eventId == CompletionEventId || hidden.Contains(Events[eventId]);

        private IndexedPlant(
            AbstractState[] states,
            AbstractEvent[] events,
            Dictionary<AbstractEvent, int> eventIds,
            int initialStateId,
            List<(int EventId, int Dest)>[] outgoing)
        {
            States = states;
            Events = events;
            EventIds = eventIds;
            InitialStateId = initialStateId;
            Outgoing = outgoing;
        }

        public static IndexedPlant Build(DFA plant) => BuildCore(plant, null);

        public static IndexedPlant BuildForVerification(DFA plant, HashSet<AbstractEvent> faults) =>
            BuildCore(plant, faults);

        private static IndexedPlant BuildCore(DFA plant, HashSet<AbstractEvent>? verificationFaults)
        {
            if (plant.Size == 0 || plant.InitialState == null)
                return new IndexedPlant(Array.Empty<AbstractState>(), Array.Empty<AbstractEvent>(),
                    new Dictionary<AbstractEvent, int>(), -1, Array.Empty<List<(int, int)>>());

            var stateList = new List<AbstractState>();
            var stateIds = new Dictionary<AbstractState, int>();
            int GetStateId(AbstractState s)
            {
                if (!stateIds.TryGetValue(s, out var id))
                {
                    id = stateList.Count;
                    stateIds[s] = id;
                    stateList.Add(s);
                }
                return id;
            }

            var eventList = new List<AbstractEvent>();
            var eventIds = new Dictionary<AbstractEvent, int>();
            int GetEventId(AbstractEvent e)
            {
                if (!eventIds.TryGetValue(e, out var id))
                {
                    id = eventList.Count;
                    eventIds[e] = id;
                    eventList.Add(e);
                }
                return id;
            }

            var initId = GetStateId(plant.InitialState);
            foreach (var s in plant.States) GetStateId(s);
            foreach (var e in plant.Events) GetEventId(e);

            var outgoing = new List<(int EventId, int Dest)>[stateList.Count];
            for (var i = 0; i < outgoing.Length; i++) outgoing[i] = new List<(int, int)>();

            foreach (var t in plant.Transitions)
            {
                var u = GetStateId(t.Origin);
                var e = GetEventId(t.Trigger);
                var v = GetStateId(t.Destination);
                outgoing[u].Add((e, v));
            }

            // TCyb 2026, footnote 1. Only the private graph changes; traversal starts at initId.
            // Reserve even absent fault names so the silent loop cannot increment a counter.
            var completion = -1;
            if (verificationFaults != null && outgoing.Any(edges => edges.Count == 0))
            {
                var names = new HashSet<string>(eventList.Concat(verificationFaults).Select(e => e.ToString() ?? string.Empty));
                var name = "u_dead";
                for (var suffix = 1; names.Contains(name); suffix++) name = $"u_dead_{suffix}";
                completion = GetEventId(new Event(name, Controllability.Uncontrollable));
                for (var x = 0; x < outgoing.Length; x++)
                    if (outgoing[x].Count == 0) outgoing[x].Add((completion, x));
            }

            return new IndexedPlant(stateList.ToArray(), eventList.ToArray(), eventIds, initId, outgoing)
            {
                CompletionEventId = completion
            };
        }
    }

    internal sealed class BuiltDiagnoser
    {
        public RepeatedFaultDiagnoser Diagnoser { get; }
        public int InitialId { get; }
        public bool[] IsUncertain { get; }
        public Dictionary<(int StateId, int EventId), int> Transitions { get; }

        public BuiltDiagnoser(
            RepeatedFaultDiagnoser diagnoser,
            int initialId,
            bool[] isUncertain,
            Dictionary<(int, int), int> transitions)
        {
            Diagnoser = diagnoser;
            InitialId = initialId;
            IsUncertain = isUncertain;
            Transitions = transitions;
        }
    }

    private sealed class IntArrayComparer : IEqualityComparer<int[]>
    {
        public static readonly IntArrayComparer Instance = new IntArrayComparer();

        public bool Equals(int[]? x, int[]? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            var h = 17;
            for (var i = 0; i < obj.Length; i++)
                h = unchecked(h * 31 + obj[i]);
            return h;
        }
    }

    internal static BuiltDiagnoser BuildDiagnoserInternal(
        IndexedPlant plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent> unobs,
        int kappa,
        string name)
    {
        if (plant.States.Length == 0 || plant.InitialStateId < 0)
        {
            var emptyDfa = new DFA(Array.Empty<Transition>(), new State("Empty", Marking.Unmarked), name);
            var emptyInfo = new Dictionary<AbstractState, RepeatedFaultStateInfo>();
            var emptyDiag = new RepeatedFaultDiagnoser(emptyDfa, kappa, emptyInfo, faults.ToArray(), unobs.ToArray());
            return new BuiltDiagnoser(emptyDiag, -1, Array.Empty<bool>(), new Dictionary<(int, int), int>());
        }

        var numEvents = plant.Events.Length;
        var isFaultEvent = new bool[numEvents];
        var isUnobsEvent = new bool[numEvents];
        for (var e = 0; e < numEvents; e++)
        {
            isFaultEvent[e] = faults.Contains(plant.Events[e]);
            isUnobsEvent[e] = plant.IsHidden(e, unobs);
        }

        var stride = kappa + 1;
        var totalLabeled = plant.States.Length * stride;
        var seen = new bool[totalLabeled];
        var reached = new List<int>();
        var stack = new Stack<int>();

        int[] ComputeClosure(IEnumerable<int> seeds)
        {
            reached.Clear();
            foreach (var seed in seeds)
            {
                if (!seen[seed])
                {
                    seen[seed] = true;
                    reached.Add(seed);
                    stack.Push(seed);
                }
            }
            while (stack.Count > 0)
            {
                var curr = stack.Pop();
                var x = curr / stride;
                var c = curr % stride;
                var edges = plant.Outgoing[x];
                for (var i = 0; i < edges.Count; i++)
                {
                    var (e, dest) = edges[i];
                    if (!isUnobsEvent[e]) continue;
                    var nc = isFaultEvent[e] ? Math.Min(kappa, c + 1) : c;
                    var nextCode = dest * stride + nc;
                    if (!seen[nextCode])
                    {
                        seen[nextCode] = true;
                        reached.Add(nextCode);
                        stack.Push(nextCode);
                    }
                }
            }
            var members = reached.ToArray();
            for (var i = 0; i < members.Length; i++) seen[members[i]] = false;
            Array.Sort(members);
            return members;
        }

        var known = new Dictionary<int[], int>(IntArrayComparer.Instance);
        var memberLists = new List<int[]>();
        var diagStates = new List<State>();
        var stateInfoMap = new Dictionary<AbstractState, RepeatedFaultStateInfo>();
        var isUncertainList = new List<bool>();
        var queue = new Queue<int>();

        int Intern(int[] members)
        {
            if (known.TryGetValue(members, out var existing)) return existing;
            var id = memberLists.Count;
            known[members] = id;
            memberLists.Add(members);

            var components = new (AbstractState State, int FaultCount)[members.Length];
            var allMarked = true;
            var parts = new string[members.Length];
            for (var i = 0; i < members.Length; i++)
            {
                var x = members[i] / stride;
                var c = members[i] % stride;
                var st = plant.States[x];
                components[i] = (st, c);
                if (!st.IsMarked) allMarked = false;
                parts[i] = $"{st}:{c}";
            }

            var info = new RepeatedFaultStateInfo(kappa, components);
            var labelSuffix = info.IsKappaCertain ? $"[F>={kappa}]" : info.IsKappaUncertain ? $"[U:{info.MinFaultCount}..{kappa}]" : $"[N:{info.MaxFaultCount}]";
            var dState = new State($"{{{string.Join(",", parts)}}}{labelSuffix}", allMarked ? Marking.Marked : Marking.Unmarked);
            diagStates.Add(dState);
            stateInfoMap[dState] = info;
            isUncertainList.Add(info.IsKappaUncertain);
            queue.Enqueue(id);
            return id;
        }

        var initMembers = ComputeClosure(new[] { plant.InitialStateId * stride });
        var initDiagId = Intern(initMembers);

        var dfaTransitions = new List<Transition>();
        var diagTransitionMap = new Dictionary<(int, int), int>();
        var buckets = new List<int>[numEvents];
        var activeEvents = new List<int>();

        while (queue.Count > 0)
        {
            var currId = queue.Dequeue();
            var members = memberLists[currId];
            activeEvents.Clear();

            for (var i = 0; i < members.Length; i++)
            {
                var x = members[i] / stride;
                var c = members[i] % stride;
                var edges = plant.Outgoing[x];
                for (var j = 0; j < edges.Count; j++)
                {
                    var (e, dest) = edges[j];
                    if (isUnobsEvent[e]) continue;
                    var nc = isFaultEvent[e] ? Math.Min(kappa, c + 1) : c;
                    var bucket = buckets[e];
                    if (bucket == null)
                    {
                        bucket = new List<int>();
                        buckets[e] = bucket;
                    }
                    if (bucket.Count == 0) activeEvents.Add(e);
                    bucket.Add(dest * stride + nc);
                }
            }

            for (var i = 0; i < activeEvents.Count; i++)
            {
                var e = activeEvents[i];
                var bucket = buckets[e];
                var nextMembers = ComputeClosure(bucket);
                bucket.Clear();
                var nextId = Intern(nextMembers);
                diagTransitionMap[(currId, e)] = nextId;
                dfaTransitions.Add(new Transition(diagStates[currId], plant.Events[e], diagStates[nextId]));
            }
        }

        var dfa = new DFA(dfaTransitions, diagStates[initDiagId], name);
        var diagnoser = new RepeatedFaultDiagnoser(dfa, kappa, stateInfoMap, faults.ToArray(), unobs.ToArray());
        return new BuiltDiagnoser(diagnoser, initDiagId, isUncertainList.ToArray(), diagTransitionMap);
    }

    private static RepeatedFaultDiagnosisResult VerifyCentralizedDiagnoser(
        IndexedPlant plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent> unobs,
        int kappa,
        string plantName)
    {
        var built = BuildDiagnoserInternal(plant, faults, unobs, kappa, $"Diagnoser_k{kappa}({plantName})");
        var res = CheckProductDiagnoserIndeterminateCycles(plant, faults, new[] { unobs }, new[] { built }, kappa);
        return new RepeatedFaultDiagnosisResult(res.IsDiagnosable, kappa, res.WitnessPrefix, res.WitnessCycle, built.Diagnoser);
    }

    private static RepeatedFaultDiagnosisResult VerifyCodiagnosableDiagnoser(
        IndexedPlant plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent>[] sites,
        int kappa,
        string plantName)
    {
        var builtSites = new BuiltDiagnoser[sites.Length];
        for (var s = 0; s < sites.Length; s++)
            builtSites[s] = BuildDiagnoserInternal(plant, faults, sites[s], kappa, $"Diagnoser_k{kappa}_S{s + 1}({plantName})");

        return CheckProductDiagnoserIndeterminateCycles(plant, faults, sites, builtSites, kappa);
    }

    private static RepeatedFaultDiagnosisResult CheckProductDiagnoserIndeterminateCycles(
        IndexedPlant plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent>[] sites,
        BuiltDiagnoser[] builtSites,
        int kappa)
    {
        var numEvents = plant.Events.Length;
        var isFaultEvent = new bool[numEvents];
        var isUnobs = new bool[sites.Length][];
        for (var e = 0; e < numEvents; e++)
            isFaultEvent[e] = faults.Contains(plant.Events[e]);
        for (var s = 0; s < sites.Length; s++)
        {
            isUnobs[s] = new bool[numEvents];
            for (var e = 0; e < numEvents; e++)
                isUnobs[s][e] = plant.IsHidden(e, sites[s]);
        }

        // State tuple: [x, c, d_0, d_1, ..., d_{m-1}]
        var tupleLen = 2 + sites.Length;
        var stateMap = new Dictionary<int[], int>(IntArrayComparer.Instance);
        var tuples = new List<int[]>();
        var parents = new List<(int From, int EventId)>();
        var adj = new List<List<(int EventId, int To)>>();
        var isTarget = new List<bool>();

        int Intern(int[] tuple, int from, int evId)
        {
            if (stateMap.TryGetValue(tuple, out var id)) return id;
            id = tuples.Count;
            stateMap[tuple] = id;
            tuples.Add(tuple);
            parents.Add((from, evId));
            adj.Add(new List<(int, int)>());

            var target = tuple[1] >= kappa;
            if (target)
            {
                for (var s = 0; s < sites.Length; s++)
                {
                    if (!builtSites[s].IsUncertain[tuple[2 + s]])
                    {
                        target = false;
                        break;
                    }
                }
            }
            isTarget.Add(target);
            return id;
        }

        var init = new int[tupleLen];
        init[0] = plant.InitialStateId;
        init[1] = 0;
        for (var s = 0; s < sites.Length; s++) init[2 + s] = builtSites[s].InitialId;
        Intern(init, -1, -1);

        for (var i = 0; i < tuples.Count; i++)
        {
            var curr = tuples[i];
            var x = curr[0];
            var c = curr[1];
            var edges = plant.Outgoing[x];
            for (var j = 0; j < edges.Count; j++)
            {
                var (e, dest) = edges[j];
                var next = new int[tupleLen];
                next[0] = dest;
                next[1] = isFaultEvent[e] ? Math.Min(kappa, c + 1) : c;
                var ok = true;
                for (var s = 0; s < sites.Length; s++)
                {
                    var d = curr[2 + s];
                    if (isUnobs[s][e])
                    {
                        next[2 + s] = d;
                    }
                    else if (builtSites[s].Transitions.TryGetValue((d, e), out var nd))
                    {
                        next[2 + s] = nd;
                    }
                    else
                    {
                        ok = false;
                        break;
                    }
                }
                if (!ok) continue;
                var nextId = Intern(next, i, e);
                adj[i].Add((e, nextId));
            }
        }

        var cycle = FindTargetCycle(tuples.Count, isTarget, adj, parents, plant);
        if (cycle == null)
            return new RepeatedFaultDiagnosisResult(true, kappa, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        return new RepeatedFaultDiagnosisResult(false, kappa, cycle.Value.Prefix, cycle.Value.Cycle);
    }

    internal static RepeatedFaultDiagnosisResult VerifyCodiagnosableVerifier(
        IndexedPlant plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent>[] sites,
        int kappa)
    {
        if (plant.States.Length == 0 || plant.InitialStateId < 0)
            return new RepeatedFaultDiagnosisResult(true, kappa, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var numEvents = plant.Events.Length;
        var isFaultEvent = new bool[numEvents];
        var anyFaultInPlant = false;
        for (var e = 0; e < numEvents; e++)
        {
            isFaultEvent[e] = faults.Contains(plant.Events[e]);
            if (isFaultEvent[e]) anyFaultInPlant = true;
        }
        if (!anyFaultInPlant)
            return new RepeatedFaultDiagnosisResult(true, kappa, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        var m = sites.Length;
        var isUnobs = new bool[m][];
        for (var s = 0; s < m; s++)
        {
            isUnobs[s] = new bool[numEvents];
            for (var e = 0; e < numEvents; e++)
                isUnobs[s][e] = plant.IsHidden(e, sites[s]);
        }

        var stride = kappa + 1;
        var matchCache = new Dictionary<(int Site, int LabeledState, int EventId), int[]>();

        int[] Match(int site, int labeledState, int evId)
        {
            var key = (site, labeledState, evId);
            if (matchCache.TryGetValue(key, out var cached)) return cached;
            if (isUnobs[site][evId])
                return matchCache[key] = new[] { labeledState };

            var destinations = new HashSet<int>();
            var visited = new HashSet<int> { labeledState };
            var stack = new Stack<int>();
            stack.Push(labeledState);

            while (stack.Count > 0)
            {
                var curr = stack.Pop();
                var x = curr / stride;
                var c = curr % stride;
                var edges = plant.Outgoing[x];
                for (var i = 0; i < edges.Count; i++)
                {
                    var (e, dest) = edges[i];
                    var nc = isFaultEvent[e] ? c + 1 : c;
                    if (nc >= kappa) continue; // Confounding run must stay strictly below kappa faults.
                    var nextCode = dest * stride + nc;
                    if (e == evId)
                    {
                        destinations.Add(nextCode);
                    }
                    else if (isUnobs[site][e] && visited.Add(nextCode))
                    {
                        stack.Push(nextCode);
                    }
                }
            }

            var arr = destinations.ToArray();
            matchCache[key] = arr;
            return arr;
        }

        // Verifier tuple: [faultyLabeledState, site0ConfLabeledState, ..., site{m-1}ConfLabeledState]
        var tupleLen = 1 + m;
        var stateMap = new Dictionary<int[], int>(IntArrayComparer.Instance);
        var tuples = new List<int[]>();
        var parents = new List<(int From, int EventId)>();
        var adj = new List<List<(int EventId, int To)>>();
        var isTarget = new List<bool>();

        int Intern(int[] tuple, int from, int evId)
        {
            if (stateMap.TryGetValue(tuple, out var id)) return id;
            id = tuples.Count;
            stateMap[tuple] = id;
            tuples.Add(tuple);
            parents.Add((from, evId));
            adj.Add(new List<(int, int)>());
            isTarget.Add((tuple[0] % stride) >= kappa);
            return id;
        }

        var init = new int[tupleLen];
        var initCode = plant.InitialStateId * stride;
        for (var i = 0; i < tupleLen; i++) init[i] = initCode;
        Intern(init, -1, -1);

        for (var i = 0; i < tuples.Count; i++)
        {
            var curr = tuples[i];
            var x0 = curr[0] / stride;
            var c0 = curr[0] % stride;
            var edges = plant.Outgoing[x0];

            for (var j = 0; j < edges.Count; j++)
            {
                var (e, dest0) = edges[j];
                var nc0 = isFaultEvent[e] ? Math.Min(kappa, c0 + 1) : c0;
                var nextFaultyCode = dest0 * stride + nc0;

                var choices = new int[m][];
                var empty = false;
                for (var s = 0; s < m; s++)
                {
                    choices[s] = Match(s, curr[1 + s], e);
                    if (choices[s].Length == 0)
                    {
                        empty = true;
                        break;
                    }
                }
                if (empty) continue;

                var pos = new int[m];
                while (true)
                {
                    var next = new int[tupleLen];
                    next[0] = nextFaultyCode;
                    for (var s = 0; s < m; s++) next[1 + s] = choices[s][pos[s]];
                    var nextId = Intern(next, i, e);
                    adj[i].Add((e, nextId));

                    var d = 0;
                    while (d < m && ++pos[d] == choices[d].Length)
                        pos[d++] = 0;
                    if (d == m) break;
                }
            }
        }

        var cycle = FindTargetCycle(tuples.Count, isTarget, adj, parents, plant);
        if (cycle == null)
            return new RepeatedFaultDiagnosisResult(true, kappa, Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>());

        return new RepeatedFaultDiagnosisResult(false, kappa, cycle.Value.Prefix, cycle.Value.Cycle);
    }

    /// <summary>
    /// Runs iterative Tarjan's SCC algorithm on the subgraph induced by <paramref name="isTarget"/>
    /// and extracts a prefix and cycle through a vertex satisfying <paramref name="mustVisit"/> if specified.
    /// </summary>
    internal static (AbstractEvent[] Prefix, AbstractEvent[] Cycle)? FindTargetCycle(
        int vertexCount,
        IReadOnlyList<bool> isTarget,
        IReadOnlyList<List<(int EventId, int To)>> adj,
        IReadOnlyList<(int From, int EventId)> parents,
        IndexedPlant plant,
        Predicate<int>? mustVisit = null)
    {
        var events = plant.Events;
        var index = new int[vertexCount];
        var lowlink = new int[vertexCount];
        var onStack = new bool[vertexCount];
        for (var i = 0; i < vertexCount; i++) index[i] = -1;

        var tarjanStack = new Stack<int>();
        var callStack = new Stack<(int Node, int EdgeIndex)>();
        var currentIndex = 0;
        List<int>? witnessScc = null;

        for (var start = 0; start < vertexCount && witnessScc == null; start++)
        {
            if (!isTarget[start] || index[start] != -1) continue;

            index[start] = lowlink[start] = currentIndex++;
            tarjanStack.Push(start);
            onStack[start] = true;
            callStack.Push((start, 0));

            while (callStack.Count > 0 && witnessScc == null)
            {
                var (u, edgeIdx) = callStack.Pop();
                var edges = adj[u];

                if (edgeIdx < edges.Count)
                {
                    callStack.Push((u, edgeIdx + 1));
                    var v = edges[edgeIdx].To;
                    if (!isTarget[v]) continue;

                    if (index[v] == -1)
                    {
                        index[v] = lowlink[v] = currentIndex++;
                        tarjanStack.Push(v);
                        onStack[v] = true;
                        callStack.Push((v, 0));
                    }
                    else if (onStack[v])
                    {
                        if (index[v] < lowlink[u]) lowlink[u] = index[v];
                    }
                }
                else
                {
                    if (lowlink[u] == index[u])
                    {
                        var scc = new List<int>();
                        while (true)
                        {
                            var w = tarjanStack.Pop();
                            onStack[w] = false;
                            scc.Add(w);
                            if (w == u) break;
                        }

                        var hasCycle = scc.Count > 1;
                        if (!hasCycle)
                        {
                            var single = scc[0];
                            var selfEdges = adj[single];
                            for (var k = 0; k < selfEdges.Count; k++)
                            {
                                if (selfEdges[k].To == single)
                                {
                                    hasCycle = true;
                                    break;
                                }
                            }
                        }

                        if (hasCycle && (mustVisit == null || scc.Exists(mustVisit)))
                        {
                            witnessScc = scc;
                            break;
                        }
                    }

                    if (callStack.Count > 0)
                    {
                        var parent = callStack.Peek().Node;
                        if (lowlink[u] < lowlink[parent]) lowlink[parent] = lowlink[u];
                    }
                }
            }
        }

        if (witnessScc == null) return null;

        var sccSet = new HashSet<int>(witnessScc);
        // Pick the earliest-discovered vertex in the SCC for a short prefix.
        var anchor = int.MaxValue;
        foreach (var vertex in witnessScc)
            if (vertex < anchor && (mustVisit == null || mustVisit(vertex))) anchor = vertex;

        // Reconstruct prefix from vertex 0 to anchor.
        var prefixList = new List<AbstractEvent>();
        var cur = anchor;
        while (parents[cur].From >= 0)
        {
            prefixList.Add(events[parents[cur].EventId]);
            cur = parents[cur].From;
        }
        prefixList.Reverse();

        // Find a shortest non-empty cycle from anchor back to anchor within sccSet.
        var cyclePrev = new Dictionary<int, (int From, int EventId)>();
        var bfs = new Queue<int>();
        var foundSelf = -1;
        foreach (var (evId, to) in adj[anchor])
        {
            if (!sccSet.Contains(to)) continue;
            if (to == anchor)
            {
                foundSelf = evId;
                break;
            }
            if (!cyclePrev.ContainsKey(to))
            {
                cyclePrev[to] = (anchor, evId);
                bfs.Enqueue(to);
            }
        }

        AbstractEvent[] cycleArr;
        if (foundSelf >= 0)
        {
            // A completion step changes no component. It can only be a self-loop, never a prefix edge.
            cycleArr = foundSelf == plant.CompletionEventId ? Array.Empty<AbstractEvent>() : new[] { events[foundSelf] };
        }
        else
        {
            var closingEdge = (-1, -1);
            while (bfs.Count > 0 && closingEdge.Item1 < 0)
            {
                var u = bfs.Dequeue();
                foreach (var (evId, to) in adj[u])
                {
                    if (!sccSet.Contains(to)) continue;
                    if (to == anchor)
                    {
                        closingEdge = (u, evId);
                        break;
                    }
                    if (!cyclePrev.ContainsKey(to))
                    {
                        cyclePrev[to] = (u, evId);
                        bfs.Enqueue(to);
                    }
                }
            }

            var cycleList = new List<AbstractEvent> { events[closingEdge.Item2] };
            var node = closingEdge.Item1;
            while (node != anchor)
            {
                var (prev, evId) = cyclePrev[node];
                cycleList.Add(events[evId]);
                node = prev;
            }
            cycleList.Reverse();
            cycleArr = cycleList.ToArray();
        }

        return (prefixList.ToArray(), cycleArr);
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Builds the <c>kappa</c>-diagnoser automaton for a single repeated fault event.</summary>
    /// <remarks>No deadlock completion is performed. Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvent">The fault event whose repeated occurrences are diagnosed.</param>
    /// <param name="unobservableEvents">The unobservable event set.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> supporting online diagnosis and uncertainty inspection.</returns>
    public RepeatedFaultDiagnoser BuildRepeatedFaultDiagnoser(
        AbstractEvent faultEvent,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa) =>
        RepeatedFaultDiagnosisAlgorithms.BuildRepeatedFaultDiagnoser(this, faultEvent, unobservableEvents, kappa);

    /// <summary>Builds the <c>kappa</c>-diagnoser automaton for a repeated fault event class.</summary>
    /// <remarks>No deadlock completion is performed. Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="unobservableEvents">The unobservable event set.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <returns>A <see cref="RepeatedFaultDiagnoser"/> supporting online diagnosis and uncertainty inspection.</returns>
    public RepeatedFaultDiagnoser BuildRepeatedFaultDiagnoser(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa) =>
        RepeatedFaultDiagnosisAlgorithms.BuildRepeatedFaultDiagnoser(this, faultEvents, unobservableEvents, kappa);

    /// <summary>Tests centralized <c>kappa</c>-diagnosability for a single fault event.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvent">The fault event to diagnose.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsRepeatedFaultDiagnosable(
        AbstractEvent faultEvent,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser) =>
        RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultDiagnosable(this, faultEvent, unobservableEvents, kappa, method);

    /// <summary>Tests centralized <c>kappa</c>-diagnosability for a fault event class.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsRepeatedFaultDiagnosable(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser) =>
        RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultDiagnosable(this, faultEvents, unobservableEvents, kappa, method);

    /// <summary>Alias for <see cref="IsRepeatedFaultDiagnosable(AbstractEvent, IEnumerable{AbstractEvent}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvent">The fault event to diagnose.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsKappaDiagnosable(
        AbstractEvent faultEvent,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser) =>
        RepeatedFaultDiagnosisAlgorithms.IsKappaDiagnosable(this, faultEvent, unobservableEvents, kappa, method);

    /// <summary>Alias for <see cref="IsRepeatedFaultDiagnosable(IEnumerable{AbstractEvent}, IEnumerable{AbstractEvent}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="unobservableEvents">The unobservable events.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsKappaDiagnosable(
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Diagnoser) =>
        RepeatedFaultDiagnosisAlgorithms.IsKappaDiagnosable(this, faultEvents, unobservableEvents, kappa, method);

    /// <summary>Tests decentralized <c>kappa</c>-codiagnosability for a single fault event.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvent">The fault event to codiagnose.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsRepeatedFaultCodiagnosable(
        AbstractEvent faultEvent,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultCodiagnosable(this, faultEvent, siteUnobservableEvents, kappa, method);

    /// <summary>Tests decentralized <c>kappa</c>-codiagnosability for a fault event class.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsRepeatedFaultCodiagnosable(
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        RepeatedFaultDiagnosisAlgorithms.IsRepeatedFaultCodiagnosable(this, faultEvents, siteUnobservableEvents, kappa, method);

    /// <summary>Alias for <see cref="IsRepeatedFaultCodiagnosable(AbstractEvent, IReadOnlyList{IEnumerable{AbstractEvent}}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvent">The fault event to codiagnose.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsKappaCodiagnosable(
        AbstractEvent faultEvent,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        RepeatedFaultDiagnosisAlgorithms.IsKappaCodiagnosable(this, faultEvent, siteUnobservableEvents, kappa, method);

    /// <summary>Alias for <see cref="IsRepeatedFaultCodiagnosable(IEnumerable{AbstractEvent}, IReadOnlyList{IEnumerable{AbstractEvent}}, int, RepeatedFaultVerificationMethod)"/>.</summary>
    /// <remarks>Verification adds silent self-loops at deadlocks, hidden at every site and omitted from witnesses.
    /// Observable faults are supported as an extension.</remarks>
    /// <param name="faultEvents">Events counted jointly. For per-type analysis, use the single-event overload for each fault.</param>
    /// <param name="siteUnobservableEvents">One unobservable event set per local observation site.</param>
    /// <param name="kappa">The target fault repetition threshold (at least 1).</param>
    /// <param name="method">The verification method.</param>
    /// <returns>A <see cref="RepeatedFaultDiagnosisResult"/> with witness prefix and cycle when false.</returns>
    public RepeatedFaultDiagnosisResult IsKappaCodiagnosable(
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents,
        int kappa,
        RepeatedFaultVerificationMethod method = RepeatedFaultVerificationMethod.Verifier) =>
        RepeatedFaultDiagnosisAlgorithms.IsKappaCodiagnosable(this, faultEvents, siteUnobservableEvents, kappa, method);
}
